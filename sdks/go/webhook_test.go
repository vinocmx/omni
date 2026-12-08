package omni

import (
	"errors"
	"testing"
	"time"
)

type webhookVector struct {
	Name      string `json:"name"`
	Secret    string `json:"secret"`
	Body      string `json:"body"`
	Now       int64  `json:"now"`
	Tolerance int64  `json:"tolerance"`
	Header    string `json:"header"`
	Valid     bool   `json:"valid"`
	Reason    string `json:"reason"`
}

func TestWebhookConformanceVectors(t *testing.T) {
	var doc struct {
		Vectors []webhookVector `json:"vectors"`
	}
	loadJSON(t, "../conformance/webhook-vectors.json", &doc)
	if len(doc.Vectors) < 20 {
		t.Fatalf("only %d vectors", len(doc.Vectors))
	}
	for _, v := range doc.Vectors {
		v := v
		t.Run(v.Name, func(t *testing.T) {
			opts := []WebhookOption{WebhookNow(time.Unix(v.Now, 0)), WebhookTolerance(time.Duration(v.Tolerance) * time.Second)}
			err := VerifyWebhook(v.Secret, []byte(v.Body), v.Header, opts...)
			if IsValidWebhook(v.Secret, []byte(v.Body), v.Header, opts...) != v.Valid {
				t.Fatalf("IsValidWebhook = %v, want %v (%v)", !v.Valid, v.Valid, err)
			}
			if v.Valid {
				if err != nil {
					t.Fatal(err)
				}
				ev, err := ConstructEvent(v.Secret, []byte(v.Body), v.Header, opts...)
				if err != nil || ev == nil {
					t.Fatalf("ConstructEvent: %v %v", ev, err)
				}
				return
			}
			var se *WebhookSignatureError
			if !errors.As(err, &se) || se.Reason != v.Reason {
				t.Fatalf("err = %v, want reason %s", err, v.Reason)
			}
			if ev, err := ConstructEvent(v.Secret, []byte(v.Body), v.Header, opts...); ev != nil || err == nil {
				t.Fatal("ConstructEvent must fail on a bad signature")
			}
		})
	}
}

func TestSignWebhookRoundTrip(t *testing.T) {
	body := []byte(`{"status":"delivered","n":"ñ"}`)
	at := time.Unix(1731312000, 0)
	h := SignWebhook("whsec_fake", body, at)
	if h != SignWebhookUnix("whsec_fake", body, 1731312000) || h[:13] != "t=1731312000," {
		t.Fatalf("header = %s", h)
	}
	if err := VerifyWebhook("whsec_fake", body, h, WebhookNow(at.Add(time.Minute))); err != nil {
		t.Fatal(err)
	}
	if IsValidWebhook("whsec_other", body, h, WebhookNow(at)) {
		t.Fatal("wrong secret accepted")
	}
	// default tolerance 300 s, default clock
	old := SignWebhook("whsec_fake", body, time.Now().Add(-time.Hour))
	if IsValidWebhook("whsec_fake", body, old) {
		t.Fatal("hour-old signature accepted")
	}
	fresh := SignWebhook("whsec_fake", body, time.Now())
	if !IsValidWebhook("whsec_fake", body, fresh) {
		t.Fatal("fresh signature rejected")
	}
	var out struct {
		Status string `json:"status"`
	}
	if err := ConstructEventInto("whsec_fake", body, fresh, &out); err != nil || out.Status != "delivered" {
		t.Fatalf("%v %+v", err, out)
	}
	// valid signature over a body that is not JSON
	nj := []byte("not json")
	if _, err := ConstructEvent("whsec_fake", nj, SignWebhook("whsec_fake", nj, time.Now())); err == nil {
		t.Fatal("expected a JSON error")
	}
}
