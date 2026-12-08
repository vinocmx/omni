package omni

import (
	"context"
	"errors"
	"net/http"
	"net/url"
	"reflect"
	"regexp"
	"strconv"
	"sync"
	"testing"
	"time"
)

type waitScript struct {
	mu      sync.Mutex
	clock   time.Time
	queries []url.Values
	paths   []string
	replies []string // one per request; the last repeats
}

func (s *waitScript) now() time.Time { s.mu.Lock(); defer s.mu.Unlock(); return s.clock }

func (s *waitScript) handler(w http.ResponseWriter, r *http.Request) {
	s.mu.Lock()
	defer s.mu.Unlock()
	q := r.URL.Query()
	s.queries = append(s.queries, q)
	s.paths = append(s.paths, r.URL.Path+"?"+r.Method)
	reply := s.replies[min(len(s.queries)-1, len(s.replies)-1)]
	if reply == "" || reply == `{"timed_out":true,"data":null}` {
		secs, _ := strconv.Atoi(q.Get("timeout"))
		s.clock = s.clock.Add(time.Duration(secs) * time.Second) // the server held the request
	}
	writeJSON(w, 200, reply)
}

func newWaitHarness(t *testing.T, replies ...string) (*harness, *waitScript) {
	s := &waitScript{clock: time.Date(2026, 11, 12, 10, 0, 0, 0, time.UTC), replies: replies}
	return newHarness(t, s.handler, withNow(s.now)), s
}

const timedOut = `{"timed_out":true,"data":null}`

func TestWaitForMessageLoopsOnTimedOut(t *testing.T) {
	h, s := newWaitHarness(t, timedOut, timedOut, `{"timed_out":false,"data":{"id":"M1","body":"Code 4821","otp_candidates":["4821"]}}`)
	msg, err := h.c.WaitForMessage(context.Background(), testAC, "+5215511111111", WaitSince("M0"))
	if err != nil {
		t.Fatal(err)
	}
	if msg["id"] != "M1" || len(s.queries) != 3 {
		t.Fatalf("msg=%v requests=%d", msg, len(s.queries))
	}
	if s.paths[0] != "/companies/"+testAC+"/numbers/+5215511111111/messages:wait?GET" {
		t.Fatalf("path = %s", s.paths[0])
	}
	for _, q := range s.queries {
		if q.Get("since") != "M0" || q.Get("timeout") != "25" {
			t.Fatalf("query = %v", q)
		}
	}
}

func TestWaitForMessageMatchSkipsAndContinuesFromThatMessage(t *testing.T) {
	h, s := newWaitHarness(t,
		`{"timed_out":false,"data":{"id":"M1","body":"hello"}}`,
		`{"timed_out":false,"data":{"id":"M2","body":"spam"}}`,
		`{"timed_out":false,"data":{"id":"M3","body":"Your code is 998877"}}`)
	msg, err := h.c.WaitForMessage(context.Background(), testAC, "+5215511111111",
		WaitMatchBody(regexp.MustCompile(`code is \d+`)))
	if err != nil {
		t.Fatal(err)
	}
	if msg["id"] != "M3" {
		t.Fatalf("msg = %v", msg)
	}
	var sinces []string
	for _, q := range s.queries {
		sinces = append(sinces, q.Get("since"))
	}
	if !reflect.DeepEqual(sinces, []string{"", "M1", "M2"}) {
		t.Fatalf("since sequence = %v", sinces)
	}
}

func TestWaitForMessageOverallTimeout(t *testing.T) {
	h, s := newWaitHarness(t, timedOut)
	_, err := h.c.WaitForMessage(context.Background(), testAC, "+5215511111111", WaitTimeout(60*time.Second))
	var te *TimeoutError
	if !errors.As(err, &te) || !errors.Is(err, ErrVinoc) {
		t.Fatalf("err = %T %v", err, err)
	}
	var got []string
	for _, q := range s.queries {
		got = append(got, q.Get("timeout"))
	}
	// min(pollTimeout=25, remaining): 25, 25, 10
	if !reflect.DeepEqual(got, []string{"25", "25", "10"}) {
		t.Fatalf("timeouts = %v", got)
	}
}

func TestWaitForMessageErrorsAndCancellation(t *testing.T) {
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, 404, `{"error":{"code":"not_found","message":"no such number"}}`)
	})
	_, err := h.c.WaitForMessage(context.Background(), testAC, "+5215511111111")
	var nf *NotFoundError
	if !errors.As(err, &nf) {
		t.Fatalf("err = %T %v", err, err)
	}
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	if _, err := h.c.WaitForMessage(ctx, testAC, "+5215511111111"); !errors.Is(err, context.Canceled) {
		t.Fatalf("err = %v", err)
	}
}

func TestWaitForCode(t *testing.T) {
	t.Run("otp candidates first", func(t *testing.T) {
		h, _ := newWaitHarness(t, timedOut, `{"timed_out":false,"data":{"id":"M1","body":"Use 111111 or ref 22222222","otp_candidates":["654321"]}}`)
		code, err := h.c.WaitForCode(context.Background(), testAC, "+5215511111111")
		if err != nil || code != "654321" {
			t.Fatalf("%q %v", code, err)
		}
	})
	t.Run("regex fallback and skipping messages without a code", func(t *testing.T) {
		h, s := newWaitHarness(t,
			`{"timed_out":false,"data":{"id":"M1","body":"welcome"}}`,
			`{"timed_out":false,"data":{"id":"M2","body":"Tu código: 123456 ñandú"}}`)
		code, err := h.c.WaitForCode(context.Background(), testAC, "+5215511111111")
		if err != nil || code != "123456" || s.queries[1].Get("since") != "M1" {
			t.Fatalf("%q %v %v", code, err, s.queries)
		}
	})
	t.Run("custom pattern", func(t *testing.T) {
		h, _ := newWaitHarness(t, `{"timed_out":false,"data":{"id":"M1","body":"G-ABC123 is your code"}}`)
		code, err := h.c.WaitForCode(context.Background(), testAC, "+5215511111111", WaitCodePattern(regexp.MustCompile(`G-[A-Z0-9]+`)))
		if err != nil || code != "G-ABC123" {
			t.Fatalf("%q %v", code, err)
		}
	})
	t.Run("timeout", func(t *testing.T) {
		h, _ := newWaitHarness(t, timedOut)
		_, err := h.c.WaitForCode(context.Background(), testAC, "+5215511111111", WaitTimeout(30*time.Second), WaitPollTimeout(10*time.Second))
		var te *TimeoutError
		if !errors.As(err, &te) {
			t.Fatalf("err = %v", err)
		}
	})
}
