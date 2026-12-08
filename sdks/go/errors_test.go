package omni

import (
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"reflect"
	"testing"
	"time"
)

type errCase struct {
	Status  int               `json:"status"`
	Headers map[string]string `json:"headers"`
	Body    json.RawMessage   `json:"body"`
	RawBody *string           `json:"raw_body"`
	Class   string            `json:"class"`
	Code    string            `json:"code"`
	TopUp   map[string]any    `json:"top_up"`
	Fields  map[string]any    `json:"fields"`
	RetryAf *float64          `json:"retry_after"`
}

func TestErrorMappingConformance(t *testing.T) {
	var doc struct {
		Cases []errCase `json:"cases"`
	}
	loadJSON(t, "../conformance/errors.json", &doc)
	if len(doc.Cases) < 15 {
		t.Fatalf("only %d cases loaded", len(doc.Cases))
	}
	for _, tc := range doc.Cases {
		tc := tc
		name := tc.Class + "/" + tc.Code
		t.Run(name, func(t *testing.T) {
			h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
				for k, v := range tc.Headers {
					w.Header().Set(k, v)
				}
				w.Header().Set("X-Request-Id", "req_123")
				w.WriteHeader(tc.Status)
				if tc.RawBody != nil {
					_, _ = w.Write([]byte(*tc.RawBody))
				} else {
					_, _ = w.Write(tc.Body)
				}
			}, WithMaxRetries(0))

			check := func(t *testing.T, err error) {
				t.Helper()
				if err == nil {
					t.Fatal("no error")
				}
				if got := className(err); got != tc.Class {
					t.Fatalf("class = %s (%v), want %s", got, err, tc.Class)
				}
				var api *APIError
				if !errors.As(err, &api) || !errors.Is(err, ErrVinoc) {
					t.Fatalf("not an *APIError / ErrVinoc: %T", err)
				}
				if api.Code != tc.Code || api.Status != tc.Status || api.RequestID != "req_123" {
					t.Fatalf("api = %+v", api)
				}
				if tc.RetryAf != nil && api.RetryAfter != time.Duration(*tc.RetryAf*float64(time.Second)) {
					t.Fatalf("retry after = %v", api.RetryAfter)
				}
				if len(api.Message) > 200 {
					t.Fatalf("message not truncated: %d", len(api.Message))
				}
				switch e := err.(type) {
				case *InsufficientBalanceError:
					if !reflect.DeepEqual(e.TopUp, tc.TopUp) {
						t.Fatalf("top_up = %v", e.TopUp)
					}
				case *ValidationError:
					if !reflect.DeepEqual(e.Fields, tc.Fields) {
						t.Fatalf("fields = %v", e.Fields)
					}
				}
			}
			t.Run("Do", func(t *testing.T) {
				check(t, h.c.Do(context.Background(), "GET", "/x", nil, nil))
			})
			t.Run("generated", func(t *testing.T) {
				_, err := Result(h.c.API.NumbersAPI.NumberGet(context.Background(), testAC, "+5215511111111").Execute())
				check(t, err)
			})
			t.Run("generated without response", func(t *testing.T) {
				// Only the generated error is known: status and headers are not. The envelope still maps by code.
				_, _, err := h.c.API.NumbersAPI.NumberGet(context.Background(), testAC, "+5215511111111").Execute()
				mapped := AsError(err)
				var api *APIError
				if !errors.As(mapped, &api) {
					t.Fatalf("not mapped: %T %v", mapped, mapped)
				}
				if tc.RawBody == nil && api.Code != tc.Code {
					t.Fatalf("code = %s, want %s", api.Code, tc.Code)
				}
			})
		})
	}
}

func TestErrorHelpers(t *testing.T) {
	if AsError(nil) != nil {
		t.Fatal("nil must stay nil")
	}
	plain := errors.New("boom")
	if AsError(plain) != plain {
		t.Fatal("foreign errors pass through")
	}
	already := newAPIError(404, http.Header{}, nil)
	if AsError(already) != already {
		t.Fatal("typed errors pass through")
	}
	var nf *NotFoundError
	if !errors.As(already, &nf) || nf.Code != "http_404" || nf.Message != "Not Found" {
		t.Fatalf("%+v", already)
	}
	long := make([]byte, 500)
	for i := range long {
		long[i] = 'x'
	}
	e := newAPIError(502, http.Header{}, long).(*ServerError)
	if len(e.Message) != 200 {
		t.Fatalf("message length %d", len(e.Message))
	}
	if s := e.Error(); s == "" || len(s) > 300 {
		t.Fatalf("Error() = %q", s)
	}
	if !errors.Is(&WebhookSignatureError{Reason: "expired"}, ErrVinoc) {
		t.Fatal("WebhookSignatureError is a vinoc error")
	}
}
