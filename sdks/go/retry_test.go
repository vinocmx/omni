package omni

import (
	"context"
	"errors"
	"net/http"
	"net/http/httptest"
	"reflect"
	"sync"
	"testing"
	"time"

	"github.com/vinocmx/omni/sdks/go/generated"
)

func seq(statuses ...int) http.HandlerFunc {
	var mu sync.Mutex
	i := 0
	return func(w http.ResponseWriter, r *http.Request) {
		mu.Lock()
		s := statuses[min(i, len(statuses)-1)]
		i++
		mu.Unlock()
		if s == 429 {
			w.Header().Set("Retry-After", "2")
		}
		if s >= 300 {
			writeJSON(w, s, `{"error":{"code":"x","message":"m"}}`)
			return
		}
		writeJSON(w, s, `{"data":[],"next_cursor":null}`)
	}
}

func TestRetryOn429HonoursRetryAfter(t *testing.T) {
	h := newHarness(t, seq(429, 200))
	if _, err := Result(h.c.API.NumbersAPI.NumbersList(context.Background(), testAC).Execute()); err != nil {
		t.Fatal(err)
	}
	if h.hits.Load() != 2 || !reflect.DeepEqual(h.slept(), []time.Duration{2 * time.Second}) {
		t.Fatalf("hits=%d sleeps=%v", h.hits.Load(), h.slept())
	}
}

func TestRetryAfterHTTPDateAndCap(t *testing.T) {
	fixed := time.Date(2026, 11, 12, 10, 0, 0, 0, time.UTC)
	n := 0
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		n++
		switch n {
		case 1:
			w.Header().Set("Retry-After", fixed.Add(7*time.Second).Format(http.TimeFormat))
			writeJSON(w, 429, `{}`)
		case 2:
			w.Header().Set("Retry-After", "3600")
			writeJSON(w, 503, `{}`)
		default:
			writeJSON(w, 200, `{}`)
		}
	}, withNow(func() time.Time { return fixed }), WithMaxRetryDelay(20*time.Second))
	if _, err := h.c.Raw(context.Background(), "GET", "/x", nil); err != nil {
		t.Fatal(err)
	}
	if !reflect.DeepEqual(h.slept(), []time.Duration{7 * time.Second, 20 * time.Second}) {
		t.Fatalf("sleeps = %v", h.slept())
	}
}

func TestRetryOn503ThenSuccessWithBackoff(t *testing.T) {
	h := newHarness(t, seq(503, 502, 504, 200))
	if _, err := h.c.Raw(context.Background(), "GET", "/x", nil); err != nil {
		t.Fatal(err)
	}
	want := []time.Duration{500 * time.Millisecond, time.Second, 2 * time.Second}
	if h.hits.Load() != 4 || !reflect.DeepEqual(h.slept(), want) {
		t.Fatalf("hits=%d sleeps=%v", h.hits.Load(), h.slept())
	}
}

func TestBackoffIsFullJitterAndCapped(t *testing.T) {
	tr := &transport{maxRetryDelay: 4 * time.Second, jitter: func() float64 { return 0.5 }}
	got := []time.Duration{tr.backoff(0), tr.backoff(1), tr.backoff(2), tr.backoff(3), tr.backoff(40)}
	want := []time.Duration{250 * time.Millisecond, 500 * time.Millisecond, time.Second, 2 * time.Second, 2 * time.Second}
	if !reflect.DeepEqual(got, want) {
		t.Fatalf("got %v", got)
	}
}

func TestKeylessPostNotRetriedOn5xxButRetriedOn429(t *testing.T) {
	h := newHarness(t, seq(500, 200), WithAutoIdempotencyKey(false))
	err := h.c.Do(context.Background(), "POST", "/x", nil, nil)
	var se *ServerError
	if !errors.As(err, &se) || h.hits.Load() != 1 || len(h.slept()) != 0 {
		t.Fatalf("err=%v hits=%d", err, h.hits.Load())
	}
	h2 := newHarness(t, seq(429, 200), WithAutoIdempotencyKey(false))
	if err := h2.c.Do(context.Background(), "POST", "/x", nil, nil); err != nil || h2.hits.Load() != 2 {
		t.Fatalf("err=%v hits=%d", err, h2.hits.Load())
	}
}

func TestPostWithKeyIsRetriedOn5xxWithSameKeyAndBody(t *testing.T) {
	var keys, bodies []string
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		keys = append(keys, r.Header.Get("Idempotency-Key"))
		b := make([]byte, 64)
		n, _ := r.Body.Read(b)
		bodies = append(bodies, string(b[:n]))
		if len(keys) < 3 {
			writeJSON(w, 503, `{}`)
			return
		}
		writeJSON(w, 202, `{}`)
	})
	msg := generated.NewSendMessageBody("hi", "+5215522222222")
	resp, err := h.c.API.MessagesAPI.MessagesSend(context.Background(), testAC).SendMessageBody(*msg).IdempotencyKey("stable-key-0001").Execute()
	if err := Check(resp, err); err != nil {
		t.Fatal(err)
	}
	if len(keys) != 3 || keys[0] != "stable-key-0001" || keys[0] != keys[1] || keys[1] != keys[2] {
		t.Fatalf("keys = %v", keys)
	}
	if bodies[0] == "" || bodies[0] != bodies[2] {
		t.Fatalf("body not resent: %q", bodies)
	}
}

func TestRetriesExhaustedGivesTypedError(t *testing.T) {
	h := newHarness(t, seq(429))
	_, err := Result(h.c.API.NumbersAPI.NumbersList(context.Background(), testAC).Execute())
	var rl *RateLimitError
	if !errors.As(err, &rl) {
		t.Fatalf("err = %T %v", err, err)
	}
	if h.hits.Load() != 4 || rl.RetryAfter != 2*time.Second || rl.Status != 429 {
		t.Fatalf("hits=%d rl=%+v", h.hits.Load(), rl.APIError)
	}
	h2 := newHarness(t, seq(503), WithMaxRetries(0))
	err = h2.c.Do(context.Background(), "GET", "/x", nil, nil)
	var se *ServerError
	if !errors.As(err, &se) || h2.hits.Load() != 1 {
		t.Fatalf("err=%v hits=%d", err, h2.hits.Load())
	}
}

func TestNon429Non5xxIsNotRetried(t *testing.T) {
	h := newHarness(t, seq(404, 200))
	err := h.c.Do(context.Background(), "GET", "/x", nil, nil)
	var nf *NotFoundError
	if !errors.As(err, &nf) || h.hits.Load() != 1 {
		t.Fatalf("err=%v hits=%d", err, h.hits.Load())
	}
}

func TestTimeoutProducesTimeoutError(t *testing.T) {
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		select {
		case <-r.Context().Done():
		case <-time.After(5 * time.Second):
		}
	}, WithTimeout(40*time.Millisecond), WithMaxRetries(1))
	_, err := Result(h.c.API.NumbersAPI.NumbersList(context.Background(), testAC).Execute())
	var te *TimeoutError
	if !errors.As(err, &te) || !errors.Is(err, ErrVinoc) || !errors.Is(err, context.DeadlineExceeded) {
		t.Fatalf("err = %T %v", err, err)
	}
	if h.hits.Load() != 2 { // a GET is safe to repeat
		t.Fatalf("hits = %d", h.hits.Load())
	}
	err = h.c.Do(context.Background(), "GET", "/x", nil, nil)
	if !errors.As(err, &te) {
		t.Fatalf("Do err = %T %v", err, err)
	}
}

func TestConnectionErrorRetriedOnlyWhenSafe(t *testing.T) {
	srv := httptest.NewServer(http.NotFoundHandler())
	url := srv.URL
	srv.Close()
	c, err := NewClient(WithAPIKey("a", "b"), WithBaseURL(url), WithAutoIdempotencyKey(false),
		withSleep(func(ctx context.Context, d time.Duration) error { return nil }), withJitter(func() float64 { return 0 }))
	if err != nil {
		t.Fatal(err)
	}
	var ce *ConnectionError
	if err := c.Do(context.Background(), "GET", "/x", nil, nil); !errors.As(err, &ce) || !errors.Is(err, ErrVinoc) {
		t.Fatalf("err = %T %v", err, err)
	}
	_, err = Result(c.API.NumbersAPI.NumbersList(context.Background(), testAC).Execute())
	if !errors.As(err, &ce) {
		t.Fatalf("generated err = %T %v", err, err)
	}
	var sleeps int
	c.hc.Transport.(*transport).sleep = func(ctx context.Context, d time.Duration) error { sleeps++; return nil }
	_ = c.Do(context.Background(), "POST", "/x", nil, nil)
	if sleeps != 0 {
		t.Fatalf("keyless POST retried %d times after a network error", sleeps)
	}
	_ = c.Do(context.Background(), "GET", "/x", nil, nil)
	if sleeps != 3 {
		t.Fatalf("GET retried %d times, want 3", sleeps)
	}
}

func TestCallerCancellationIsNotRetried(t *testing.T) {
	ctx, cancel := context.WithCancel(context.Background())
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		cancel()
		<-r.Context().Done()
	})
	err := h.c.Do(ctx, "GET", "/x", nil, nil)
	if !errors.Is(err, context.Canceled) || h.hits.Load() != 1 || len(h.slept()) != 0 {
		t.Fatalf("err=%v hits=%d", err, h.hits.Load())
	}
	var ce *ConnectionError
	if errors.As(err, &ce) {
		t.Fatal("cancellation must not be a ConnectionError")
	}
}
