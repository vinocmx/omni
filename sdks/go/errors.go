package omni

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"strconv"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/vinocmx/omni/sdks/go/generated"
)

// ErrVinoc matches every error produced by this SDK: errors.Is(err, omni.ErrVinoc).
var ErrVinoc = errors.New("vinoc error")

// APIError is an HTTP answer with a non-2xx status. The more specific types below embed it, so
// errors.As(err, &apiErr) with an *APIError matches all of them, and errors.As with a specific type
// (for example *RateLimitError) selects one.
type APIError struct {
	Status     int
	Code       string
	Message    string
	Details    map[string]any
	RequestID  string // header X-Request-Id
	RetryAfter time.Duration
	Headers    http.Header // response headers (never request headers)
	Body       []byte      // raw response body
}

// Error never includes request headers or credentials.
func (e *APIError) Error() string {
	var sb strings.Builder
	fmt.Fprintf(&sb, "vinoc: %d %s", e.Status, e.Code)
	if e.Message != "" {
		sb.WriteString(": " + e.Message)
	}
	if e.RequestID != "" {
		sb.WriteString(" (request_id=" + e.RequestID + ")")
	}
	return sb.String()
}

// Is makes errors.Is(err, ErrVinoc) true.
func (e *APIError) Is(target error) bool { return target == ErrVinoc }

// IdempotencyError: idempotency_key_required, invalid_idempotency_key, idempotency_key_reuse, idempotency_in_progress.
type IdempotencyError struct{ *APIError }

// InsufficientBalanceError: code insufficient_balance. TopUp is details.top_up (suggested top-up).
type InsufficientBalanceError struct {
	*APIError
	TopUp map[string]any
}

// ValidationError: 422 validation_error. Fields is details.fields (field name to reason).
type ValidationError struct {
	*APIError
	Fields map[string]any
}

// BadRequestError: any other 400.
type BadRequestError struct{ *APIError }

// AuthenticationError: 401.
type AuthenticationError struct{ *APIError }

// PermissionError: 403.
type PermissionError struct{ *APIError }

// NotFoundError: 404.
type NotFoundError struct{ *APIError }

// ConflictError: any other 409.
type ConflictError struct{ *APIError }

// RateLimitError: 429. RetryAfter says when to retry.
type RateLimitError struct{ *APIError }

// ServerError: status >= 500.
type ServerError struct{ *APIError }

// Unwrap lets errors.As reach the embedded *APIError.
func (e *IdempotencyError) Unwrap() error         { return e.APIError }
func (e *InsufficientBalanceError) Unwrap() error { return e.APIError }
func (e *ValidationError) Unwrap() error          { return e.APIError }
func (e *BadRequestError) Unwrap() error          { return e.APIError }
func (e *AuthenticationError) Unwrap() error      { return e.APIError }
func (e *PermissionError) Unwrap() error          { return e.APIError }
func (e *NotFoundError) Unwrap() error            { return e.APIError }
func (e *ConflictError) Unwrap() error            { return e.APIError }
func (e *RateLimitError) Unwrap() error           { return e.APIError }
func (e *ServerError) Unwrap() error              { return e.APIError }

// ConnectionError: the request never produced an HTTP answer (DNS, refused, reset, TLS...).
type ConnectionError struct{ Err error }

func (e *ConnectionError) Error() string        { return "vinoc: connection error: " + e.Err.Error() }
func (e *ConnectionError) Unwrap() error        { return e.Err }
func (e *ConnectionError) Is(target error) bool { return target == ErrVinoc }

// TimeoutError: the request (or a wait helper) timed out. It satisfies net.Error and
// errors.Is(err, context.DeadlineExceeded).
type TimeoutError struct {
	Message string
	Err     error
}

func (e *TimeoutError) Error() string {
	if e.Message != "" {
		return "vinoc: timeout: " + e.Message
	}
	return "vinoc: timeout"
}
func (e *TimeoutError) Unwrap() error { return e.Err }
func (e *TimeoutError) Is(target error) bool {
	return target == ErrVinoc || target == context.DeadlineExceeded
}
func (e *TimeoutError) Timeout() bool   { return true }
func (e *TimeoutError) Temporary() bool { return true }

// WebhookSignatureError: a webhook signature did not verify. Reason is "malformed", "expired" or "mismatch".
type WebhookSignatureError struct{ Reason string }

func (e *WebhookSignatureError) Error() string {
	switch e.Reason {
	case "malformed":
		return "vinoc: malformed webhook signature header"
	case "expired":
		return "vinoc: webhook signature timestamp outside tolerance"
	default:
		return "vinoc: webhook signature mismatch"
	}
}
func (e *WebhookSignatureError) Is(target error) bool { return target == ErrVinoc }

const maxMessageBody = 200

// parseRetryAfter understands delta-seconds and HTTP-date.
func parseRetryAfter(v string, now time.Time) (time.Duration, bool) {
	v = strings.TrimSpace(v)
	if v == "" {
		return 0, false
	}
	if f, err := strconv.ParseFloat(v, 64); err == nil {
		if f < 0 {
			f = 0
		}
		return time.Duration(f * float64(time.Second)), true
	}
	if t, err := http.ParseTime(v); err == nil {
		d := t.Sub(now)
		if d < 0 {
			d = 0
		}
		return d, true
	}
	return 0, false
}

func truncate(s string, n int) string {
	if len(s) <= n {
		return s
	}
	for n > 0 && !utf8.RuneStart(s[n]) {
		n--
	}
	return s[:n]
}

// newAPIError maps an HTTP answer to the typed error (code first, then status), see conformance/errors.json.
func newAPIError(status int, h http.Header, body []byte) error {
	base := &APIError{Status: status, Headers: h.Clone(), Body: body}
	base.RequestID = h.Get("X-Request-Id")
	base.RetryAfter, _ = parseRetryAfter(h.Get("Retry-After"), time.Now())

	var env struct {
		Error *struct {
			Code    string         `json:"code"`
			Message string         `json:"message"`
			Details map[string]any `json:"details"`
		} `json:"error"`
	}
	if json.Unmarshal(body, &env) == nil && env.Error != nil && env.Error.Code != "" {
		base.Code, base.Message, base.Details = env.Error.Code, env.Error.Message, env.Error.Details
	} else {
		base.Code = "http_" + strconv.Itoa(status)
		base.Message = truncate(strings.TrimSpace(string(body)), maxMessageBody)
		if base.Message == "" {
			base.Message = http.StatusText(status)
		}
	}
	if base.Headers == nil {
		base.Headers = http.Header{}
	}

	switch base.Code {
	case "idempotency_key_required", "invalid_idempotency_key", "idempotency_key_reuse", "idempotency_in_progress":
		return &IdempotencyError{base}
	case "insufficient_balance":
		top, _ := base.Details["top_up"].(map[string]any)
		return &InsufficientBalanceError{APIError: base, TopUp: top}
	}
	switch {
	case status == 422 && base.Code == "validation_error":
		f, _ := base.Details["fields"].(map[string]any)
		return &ValidationError{APIError: base, Fields: f}
	case status == 400:
		return &BadRequestError{base}
	case status == 401:
		return &AuthenticationError{base}
	case status == 403:
		return &PermissionError{base}
	case status == 404:
		return &NotFoundError{base}
	case status == 409:
		return &ConflictError{base}
	case status == 429:
		return &RateLimitError{base}
	case status >= 500:
		return &ServerError{base}
	}
	return base
}

// AsError converts the error of a generated call into the typed errors above. The generated client reports
// every non-2xx answer as *generated.GenericOpenAPIError; pass the *http.Response that Execute() returned so that
// status and headers (Retry-After, X-Request-Id) are available (resp may be nil: the status is then read from the
// error text). Errors that are not generated API errors (transport errors, nil) are returned unchanged.
//
//	page, resp, err := client.API.NumbersAPI.NumbersList(ctx, ac).Execute()
//	err = omni.AsError(err, resp)
func AsError(err error, resp ...*http.Response) error {
	if err == nil {
		return nil
	}
	var apiErr *APIError
	if errors.As(err, &apiErr) {
		return err
	}
	var gp *generated.GenericOpenAPIError
	var body []byte
	var text string
	switch {
	case errors.As(err, &gp) && gp != nil:
		body, text = gp.Body(), gp.Error()
	default:
		var gv generated.GenericOpenAPIError
		if !errors.As(err, &gv) {
			return err
		}
		body, text = gv.Body(), gv.Error()
	}
	var r *http.Response
	if len(resp) > 0 {
		r = resp[0]
	}
	status := 0
	h := http.Header{}
	if r != nil {
		status, h = r.StatusCode, r.Header
	} else if f := strings.Fields(text); len(f) > 0 {
		status, _ = strconv.Atoi(f[0])
	}
	if status >= 300 {
		return newAPIError(status, h, body)
	}
	if status == 0 && r == nil && hasEnvelope(body) {
		// The generated client could not decode the body, so the status text is gone: the envelope still maps by code.
		return newAPIError(0, h, body)
	}
	return err
}

func hasEnvelope(body []byte) bool {
	var env struct {
		Error *struct {
			Code string `json:"code"`
		} `json:"error"`
	}
	return json.Unmarshal(body, &env) == nil && env.Error != nil && env.Error.Code != ""
}

// Result adapts a generated Execute() triple so the error is already typed:
//
//	page, err := omni.Result(client.API.NumbersAPI.NumbersList(ctx, ac).Execute())
func Result[T any](v T, resp *http.Response, err error) (T, error) {
	return v, AsError(err, resp)
}

// Check is Result for operations without a decoded body (Execute() returning only *http.Response and an error).
func Check(resp *http.Response, err error) error {
	return AsError(err, resp)
}
