package omni

import (
	"bytes"
	"context"
	"errors"
	"io"
	"log/slog"
	"math/rand/v2"
	"net"
	"net/http"
	"strings"
	"time"
)

// transport is the http.RoundTripper installed under every generated call and Do: it injects auth, the
// User-Agent and the Idempotency-Key, applies the per-attempt timeout and retries with backoff.
type transport struct {
	base          http.RoundTripper
	host          string // credentials are only sent to this host
	auth          secret
	userAgent     string
	timeout       time.Duration
	maxRetries    int
	maxRetryDelay time.Duration
	autoIdem      bool
	logger        *slog.Logger

	// injectable for tests
	sleep  func(ctx context.Context, d time.Duration) error
	jitter func() float64 // in [0, 1)
	now    func() time.Time
}

func (t transport) String() string   { return "omni.transport{auth: ***}" }
func (t transport) GoString() string { return t.String() }

func sleepCtx(ctx context.Context, d time.Duration) error {
	if d <= 0 {
		return ctx.Err()
	}
	timer := time.NewTimer(d)
	defer timer.Stop()
	select {
	case <-ctx.Done():
		return ctx.Err()
	case <-timer.C:
		return nil
	}
}

func retryableStatus(code int) bool {
	switch code {
	case 429, 500, 502, 503, 504:
		return true
	}
	return false
}

func safeMethod(m string) bool {
	switch m {
	case "", http.MethodGet, http.MethodHead, http.MethodPut, http.MethodDelete, http.MethodOptions:
		return true
	}
	return false
}

// backoff is the delay before retry number attempt+1 when the server gave no Retry-After: full jitter.
func (t *transport) backoff(attempt int) time.Duration {
	if attempt > 30 {
		attempt = 30
	}
	ceil := 500 * time.Millisecond << uint(attempt)
	if ceil <= 0 || ceil > t.maxRetryDelay {
		ceil = t.maxRetryDelay
	}
	return time.Duration(t.jitter() * float64(ceil))
}

func (t *transport) delay(attempt int, resp *http.Response) time.Duration {
	if resp != nil {
		if d, ok := parseRetryAfter(resp.Header.Get("Retry-After"), t.now()); ok {
			if d > t.maxRetryDelay {
				d = t.maxRetryDelay
			}
			return d
		}
	}
	return t.backoff(attempt)
}

type cancelBody struct {
	io.ReadCloser
	cancel context.CancelFunc
	parent context.Context
	attCtx context.Context
}

func (b *cancelBody) Read(p []byte) (int, error) {
	n, err := b.ReadCloser.Read(p)
	if err != nil && err != io.EOF && b.parent.Err() == nil && errors.Is(b.attCtx.Err(), context.DeadlineExceeded) {
		return n, &TimeoutError{Message: "reading the response body", Err: context.DeadlineExceeded}
	}
	return n, err
}

func (b *cancelBody) Close() error {
	err := b.ReadCloser.Close()
	b.cancel()
	return err
}

func isNetTimeout(err error) bool {
	var ne net.Error
	return errors.As(err, &ne) && ne.Timeout()
}

// RoundTrip implements http.RoundTripper.
func (t *transport) RoundTrip(req *http.Request) (*http.Response, error) {
	ctx := req.Context()
	if req.Body != nil {
		defer req.Body.Close()
	}
	getBody := req.GetBody
	if getBody == nil && req.Body != nil && req.Body != http.NoBody {
		b, err := io.ReadAll(req.Body)
		if err != nil {
			return nil, err
		}
		getBody = func() (io.ReadCloser, error) { return io.NopCloser(bytes.NewReader(b)), nil }
	}

	hdr := req.Header.Clone()
	if hdr == nil {
		hdr = http.Header{}
	}
	if t.host == "" || strings.EqualFold(req.URL.Host, t.host) {
		hdr.Set("Authorization", t.auth.reveal())
	}
	hdr.Set("User-Agent", t.userAgent)
	if hdr.Get("Accept") == "" {
		hdr.Set("Accept", "application/json")
	}
	idem := hdr.Get("Idempotency-Key")
	if idem == "" && req.Method != http.MethodGet && req.Method != http.MethodHead {
		if k, ok := ctx.Value(ctxKeyIdempotency).(string); ok && k != "" {
			idem = k
		} else if req.Method == http.MethodPost && t.autoIdem {
			idem = NewIdempotencyKey()
		}
		if idem != "" {
			hdr.Set("Idempotency-Key", idem) // the SAME key on every attempt
		}
	}
	retrySafe := safeMethod(req.Method) || idem != ""

	timeout := t.timeout
	if d, ok := ctx.Value(ctxKeyTimeout).(time.Duration); ok && d > 0 {
		timeout = d
	}

	for attempt := 0; ; attempt++ {
		attCtx, cancel := ctx, context.CancelFunc(func() {})
		if timeout > 0 {
			attCtx, cancel = context.WithTimeout(ctx, timeout)
		}
		r := req.Clone(attCtx)
		r.Header = hdr
		if getBody != nil {
			body, err := getBody()
			if err != nil {
				cancel()
				return nil, err
			}
			r.Body, r.GetBody = body, getBody
		}
		start := t.now()
		resp, err := t.base.RoundTrip(r)
		if err != nil {
			cancel()
			if ctx.Err() != nil {
				return nil, err // the caller cancelled or its own deadline expired: not ours to retry
			}
			if errors.Is(attCtx.Err(), context.DeadlineExceeded) || isNetTimeout(err) {
				err = &TimeoutError{Message: "request exceeded " + timeout.String(), Err: context.DeadlineExceeded}
			} else {
				err = &ConnectionError{Err: err}
			}
		} else if timeout > 0 {
			resp.Body = &cancelBody{ReadCloser: resp.Body, cancel: cancel, parent: ctx, attCtx: attCtx}
		} else {
			cancel()
		}

		if err == nil && !retryableStatus(resp.StatusCode) {
			t.logAttempt(r, resp, nil, attempt, start)
			return resp, nil
		}
		t.logAttempt(r, resp, err, attempt, start)

		retry := attempt < t.maxRetries
		if retry {
			if resp != nil && resp.StatusCode != 429 && !retrySafe {
				retry = false // 5xx on an unsafe request: it may have been processed
			}
			if resp == nil && !retrySafe {
				retry = false // network error on an unsafe request
			}
		}
		if !retry {
			if err != nil {
				return nil, err
			}
			return resp, nil
		}
		d := t.delay(attempt, resp)
		if resp != nil {
			_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, 1<<16))
			resp.Body.Close()
		}
		if t.logger != nil {
			t.logger.LogAttrs(ctx, slog.LevelDebug, "vinoc retry",
				slog.String("method", req.Method), slog.String("path", req.URL.Path),
				slog.Int("attempt", attempt+1), slog.Duration("delay", d))
		}
		if serr := t.sleep(ctx, d); serr != nil {
			return nil, serr
		}
	}
}

// logAttempt logs method, path, status and timing only: never headers, query strings or bodies.
func (t *transport) logAttempt(r *http.Request, resp *http.Response, err error, attempt int, start time.Time) {
	if t.logger == nil || !t.logger.Enabled(r.Context(), slog.LevelDebug) {
		return
	}
	attrs := []slog.Attr{
		slog.String("method", r.Method), slog.String("path", r.URL.Path),
		slog.Int("attempt", attempt+1), slog.Duration("elapsed", t.now().Sub(start)),
	}
	if resp != nil {
		attrs = append(attrs, slog.Int("status", resp.StatusCode))
		if id := resp.Header.Get("X-Request-Id"); id != "" {
			attrs = append(attrs, slog.String("request_id", id))
		}
	}
	if err != nil {
		attrs = append(attrs, slog.String("error", err.Error()))
	}
	t.logger.LogAttrs(r.Context(), slog.LevelDebug, "vinoc request", attrs...)
}

func defaultJitter() float64 { return rand.Float64() }

// Unexported options used by the tests: no real sleeping, deterministic jitter, a fake clock.
func withSleep(fn func(ctx context.Context, d time.Duration) error) Option {
	return func(c *config) { c.sleep = fn }
}
func withJitter(fn func() float64) Option { return func(c *config) { c.jitter = fn } }
func withNow(fn func() time.Time) Option  { return func(c *config) { c.now = fn } }
