package omni

import (
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"strconv"
	"strings"
	"time"
)

// SignatureHeader is the HTTP header that carries the webhook signature.
const SignatureHeader = "X-Vinoc-Signature"

// DefaultWebhookTolerance is the accepted distance between the signature timestamp and now.
const DefaultWebhookTolerance = 300 * time.Second

type webhookConfig struct {
	tolerance time.Duration
	now       func() time.Time
}

// WebhookOption tunes VerifyWebhook, IsValidWebhook and ConstructEvent.
type WebhookOption func(*webhookConfig)

// WebhookTolerance sets the tolerance (default 300 s).
func WebhookTolerance(d time.Duration) WebhookOption {
	return func(c *webhookConfig) { c.tolerance = d }
}

// WebhookNow fixes the verifier clock (tests, replays).
func WebhookNow(t time.Time) WebhookOption {
	return func(c *webhookConfig) { c.now = func() time.Time { return t } }
}

func webhookMAC(secret string, body []byte, t int64) []byte {
	m := hmac.New(sha256.New, []byte(secret))
	m.Write([]byte(strconv.FormatInt(t, 10)))
	m.Write([]byte("."))
	m.Write(body)
	return m.Sum(nil)
}

// SignWebhook returns the header value "t=<unix>,v1=<hex>" for body (tests and local simulators).
func SignWebhook(secret string, body []byte, t time.Time) string {
	return SignWebhookUnix(secret, body, t.Unix())
}

// SignWebhookUnix is SignWebhook with the timestamp as unix seconds.
func SignWebhookUnix(secret string, body []byte, unix int64) string {
	return fmt.Sprintf("t=%d,v1=%s", unix, hex.EncodeToString(webhookMAC(secret, body, unix)))
}

// VerifyWebhook checks the X-Vinoc-Signature header against the RAW request body (never a re-serialised one). It
// accepts the event when any v1 entry matches (secret rotation) and |now - t| <= tolerance. The error is a
// *WebhookSignatureError with Reason "malformed", "expired" or "mismatch".
func VerifyWebhook(secret string, body []byte, header string, opts ...WebhookOption) error {
	cfg := webhookConfig{tolerance: DefaultWebhookTolerance, now: time.Now}
	for _, o := range opts {
		o(&cfg)
	}
	var (
		ts    int64
		hasT  bool
		sigs  [][]byte
		fault = &WebhookSignatureError{Reason: "malformed"}
	)
	for _, part := range strings.Split(header, ",") {
		k, v, ok := strings.Cut(strings.TrimSpace(part), "=")
		if !ok {
			return fault
		}
		switch k {
		case "t":
			n, err := strconv.ParseInt(v, 10, 64)
			if err != nil {
				return fault
			}
			ts, hasT = n, true
		case "v1":
			b, err := hex.DecodeString(v)
			if err != nil {
				return fault
			}
			sigs = append(sigs, b)
		}
	}
	if !hasT || len(sigs) == 0 {
		return fault
	}
	diff := cfg.now().Unix() - ts
	if diff < 0 {
		diff = -diff
	}
	if diff > int64(cfg.tolerance/time.Second) {
		return &WebhookSignatureError{Reason: "expired"}
	}
	want := webhookMAC(secret, body, ts)
	ok := false
	for _, s := range sigs {
		if hmac.Equal(s, want) { // constant time; no short-circuit
			ok = true
		}
	}
	if !ok {
		return &WebhookSignatureError{Reason: "mismatch"}
	}
	return nil
}

// IsValidWebhook is VerifyWebhook reduced to a bool.
func IsValidWebhook(secret string, body []byte, header string, opts ...WebhookOption) bool {
	return VerifyWebhook(secret, body, header, opts...) == nil
}

// ConstructEvent verifies the signature, then decodes the JSON payload into a map.
func ConstructEvent(secret string, body []byte, header string, opts ...WebhookOption) (map[string]any, error) {
	var ev map[string]any
	if err := ConstructEventInto(secret, body, header, &ev, opts...); err != nil {
		return nil, err
	}
	return ev, nil
}

// ConstructEventInto verifies the signature, then decodes the JSON payload into out (your own struct).
func ConstructEventInto(secret string, body []byte, header string, out any, opts ...WebhookOption) error {
	if err := VerifyWebhook(secret, body, header, opts...); err != nil {
		return err
	}
	if err := json.Unmarshal(body, out); err != nil {
		return fmt.Errorf("omni: decoding webhook payload: %w", err)
	}
	return nil
}
