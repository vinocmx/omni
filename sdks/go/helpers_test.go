package omni

import (
	"context"
	"encoding/json"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

const (
	testSID    = "SKTESTKEY0123456789"
	testSecret = "s3cr3t-fake-value-0001"
	testAC     = "AC3F9D1B6E0A4C2"
)

type harness struct {
	c      *Client
	srv    *httptest.Server
	hits   atomic.Int32
	mu     sync.Mutex
	sleeps []time.Duration
}

func (h *harness) slept() []time.Duration {
	h.mu.Lock()
	defer h.mu.Unlock()
	return append([]time.Duration(nil), h.sleeps...)
}

// newHarness starts a mock server and a client whose sleeps are recorded, not performed, and whose jitter is 1
// (so the backoff delay equals its ceiling).
func newHarness(t *testing.T, handler http.HandlerFunc, opts ...Option) *harness {
	t.Helper()
	h := &harness{}
	h.srv = httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		h.hits.Add(1)
		handler(w, r)
	}))
	t.Cleanup(h.srv.Close)
	base := []Option{
		WithAPIKey(testSID, testSecret),
		WithBaseURL(h.srv.URL),
		withSleep(func(ctx context.Context, d time.Duration) error {
			h.mu.Lock()
			h.sleeps = append(h.sleeps, d)
			h.mu.Unlock()
			return ctx.Err()
		}),
		withJitter(func() float64 { return 1 }),
	}
	c, err := NewClient(append(base, opts...)...)
	if err != nil {
		t.Fatal(err)
	}
	h.c = c
	return h
}

func writeJSON(w http.ResponseWriter, status int, body string) {
	w.Header().Set("Content-Type", "application/json")
	w.WriteHeader(status)
	_, _ = w.Write([]byte(body))
}

func loadJSON(t *testing.T, rel string, v any) {
	t.Helper()
	b, err := os.ReadFile(rel)
	if err != nil {
		t.Fatal(err)
	}
	if err := json.Unmarshal(b, v); err != nil {
		t.Fatal(err)
	}
}

func className(err error) string {
	s := strings.TrimPrefix(strings.TrimPrefix(typeName(err), "*"), "omni.")
	if s == "APIError" {
		return "ApiError" // the contract's canonical name
	}
	return s
}

func newTestLogger(w io.Writer) *slog.Logger {
	return slog.New(slog.NewJSONHandler(w, &slog.HandlerOptions{Level: slog.LevelDebug}))
}
