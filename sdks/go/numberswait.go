package omni

import (
	"context"
	"fmt"
	"math"
	"net/http"
	"net/url"
	"regexp"
	"strconv"
	"time"
)

// Defaults of the long-poll helpers.
const (
	DefaultWaitTimeout     = 120 * time.Second
	DefaultWaitPollTimeout = 25 * time.Second
)

var defaultCodePattern = regexp.MustCompile(`\d{4,8}`)

type waitConfig struct {
	since       string
	timeout     time.Duration
	pollTimeout time.Duration
	match       func(map[string]any) bool
	pattern     *regexp.Regexp
}

// WaitOption tunes WaitForMessage and WaitForCode.
type WaitOption func(*waitConfig)

// WaitSince starts after this inbound message id (or an RFC 3339 instant).
func WaitSince(since string) WaitOption { return func(c *waitConfig) { c.since = since } }

// WaitTimeout bounds the whole wait (default 120 s).
func WaitTimeout(d time.Duration) WaitOption { return func(c *waitConfig) { c.timeout = d } }

// WaitPollTimeout is the server-side hold of each request (default 25 s, at most 30 s).
func WaitPollTimeout(d time.Duration) WaitOption { return func(c *waitConfig) { c.pollTimeout = d } }

// WaitMatch only accepts messages for which fn returns true; others are skipped (the wait continues after them).
func WaitMatch(fn func(msg map[string]any) bool) WaitOption {
	return func(c *waitConfig) { c.match = fn }
}

// WaitMatchBody only accepts messages whose body matches re.
func WaitMatchBody(re *regexp.Regexp) WaitOption {
	return WaitMatch(func(m map[string]any) bool {
		b, _ := m["body"].(string)
		return re.MatchString(b)
	})
}

// WaitCodePattern sets the regular expression WaitForCode looks for in the body (default \d{4,8}).
func WaitCodePattern(re *regexp.Regexp) WaitOption { return func(c *waitConfig) { c.pattern = re } }

func newWaitConfig(opts []WaitOption) *waitConfig {
	w := &waitConfig{timeout: DefaultWaitTimeout, pollTimeout: DefaultWaitPollTimeout, pattern: defaultCodePattern}
	for _, o := range opts {
		o(w)
	}
	if w.pollTimeout <= 0 || w.pollTimeout > 30*time.Second {
		w.pollTimeout = DefaultWaitPollTimeout
	}
	return w
}

// WaitForMessage long-polls GET /companies/{ac}/numbers/{pn}/messages:wait until an inbound message arrives (and
// passes WaitMatch). It returns the message as decoded JSON. When WaitTimeout elapses it returns *TimeoutError.
// Cancel ctx to stop earlier. Built on Do, so it works whether or not the endpoint is in the generated code.
func (c *Client) WaitForMessage(ctx context.Context, ac, pn string, opts ...WaitOption) (map[string]any, error) {
	return c.waitFor(ctx, ac, pn, newWaitConfig(opts), nil)
}

// WaitForCode waits for the next inbound message that carries a one-time code and returns it: the first
// otp_candidates entry the API extracted, else the first regex match (default \d{4,8}) in the body.
func (c *Client) WaitForCode(ctx context.Context, ac, pn string, opts ...WaitOption) (string, error) {
	w := newWaitConfig(opts)
	var code string
	_, err := c.waitFor(ctx, ac, pn, w, func(m map[string]any) bool {
		if w.match != nil && !w.match(m) {
			return false
		}
		if cands, ok := m["otp_candidates"].([]any); ok {
			for _, v := range cands {
				if s, ok := v.(string); ok && s != "" {
					code = s
					return true
				}
			}
		}
		if b, ok := m["body"].(string); ok {
			if s := w.pattern.FindString(b); s != "" {
				code = s
				return true
			}
		}
		return false
	})
	return code, err
}

func (c *Client) waitFor(ctx context.Context, ac, pn string, w *waitConfig, accept func(map[string]any) bool) (map[string]any, error) {
	if accept == nil {
		accept = w.match
	}
	deadline := c.now().Add(w.timeout)
	since := w.since
	path := fmt.Sprintf("/companies/%s/numbers/%s/messages:wait", url.PathEscape(ac), url.PathEscape(pn))
	for {
		remaining := deadline.Sub(c.now())
		if remaining <= 0 {
			return nil, &TimeoutError{Message: fmt.Sprintf("no matching message within %s", w.timeout), Err: context.DeadlineExceeded}
		}
		poll := min(w.pollTimeout, remaining)
		secs := min(max(int(math.Ceil(poll.Seconds())), 1), 30)
		q := url.Values{"timeout": {strconv.Itoa(secs)}}
		if since != "" {
			q.Set("since", since)
		}
		var res struct {
			TimedOut bool           `json:"timed_out"`
			Data     map[string]any `json:"data"`
		}
		// The HTTP timeout must exceed the server-side hold.
		err := c.Do(ctx, http.MethodGet, path, &RawOptions{Query: q, Timeout: time.Duration(secs)*time.Second + 10*time.Second}, &res)
		if err != nil {
			return nil, err
		}
		if res.TimedOut || res.Data == nil {
			continue
		}
		if accept == nil || accept(res.Data) {
			return res.Data, nil
		}
		if id, ok := res.Data["id"].(string); ok && id != "" {
			since = id // continue after the skipped message: nothing is seen twice
		}
	}
}
