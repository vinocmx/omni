package omni

import (
	"context"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/http/httptest"
	"os"
	"regexp"
	"strings"
	"testing"

	"github.com/vinocmx/omni/sdks/go/generated"
)

var uuidRe = regexp.MustCompile(`^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$`)

func typeName(v any) string { return fmt.Sprintf("%T", v) }

func TestBasicAuthUserAgentAndListRoundTrip(t *testing.T) {
	var gotAuth, gotUA, gotPath, gotQuery string
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		gotAuth, gotUA, gotPath, gotQuery = r.Header.Get("Authorization"), r.Header.Get("User-Agent"), r.URL.Path, r.URL.RawQuery
		writeJSON(w, 200, `{"data":[{"e164":"+5215511111111"}],"next_cursor":null}`)
	})
	page, err := Result(h.c.API.NumbersAPI.NumbersList(context.Background(), testAC).Limit(2).Cursor("abc").Execute())
	if err != nil {
		t.Fatal(err)
	}
	want := "Basic " + base64.StdEncoding.EncodeToString([]byte(testSID+":"+testSecret))
	if gotAuth != want {
		t.Fatalf("Authorization = %q", gotAuth)
	}
	if gotUA != "vinoc-omni-go/"+Version {
		t.Fatalf("User-Agent = %q", gotUA)
	}
	if gotPath != "/companies/"+testAC+"/numbers" {
		t.Fatalf("path = %q", gotPath)
	}
	if gotQuery != "cursor=abc&limit=2" && gotQuery != "limit=2&cursor=abc" {
		t.Fatalf("query = %q", gotQuery)
	}
	if len(page.Data) != 1 || page.GetNextCursor() != "" {
		t.Fatalf("page = %+v", page)
	}
}

func TestBearerAuth(t *testing.T) {
	var gotAuth string
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		gotAuth = r.Header.Get("Authorization")
		writeJSON(w, 200, `{}`)
	})
	c, err := NewClient(WithBearerToken("tok_fake_123"), WithBaseURL(h.srv.URL))
	if err != nil {
		t.Fatal(err)
	}
	if err := c.Do(context.Background(), "GET", "/ping", nil, nil); err != nil {
		t.Fatal(err)
	}
	if gotAuth != "Bearer tok_fake_123" {
		t.Fatalf("Authorization = %q", gotAuth)
	}
}

func TestCredentialValidation(t *testing.T) {
	t.Setenv("VINOC_KEY_SID", "")
	t.Setenv("VINOC_KEY_SECRET", "")
	if _, err := NewClient(); !errors.Is(err, ErrMissingCredentials) {
		t.Fatalf("want ErrMissingCredentials, got %v", err)
	}
	if _, err := NewClient(WithAPIKey("a", "b"), WithBearerToken("c")); err == nil {
		t.Fatal("both credentials must be rejected")
	}
	if _, err := NewClient(WithAPIKey("a", "")); err == nil {
		t.Fatal("half an API key must be rejected")
	}
	if _, err := NewClient(WithAPIKey("a", "b"), WithBaseURL("not a url")); err == nil {
		t.Fatal("bad base URL must be rejected")
	}
}

func TestEnvironmentFallback(t *testing.T) {
	var gotAuth string
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		gotAuth = r.Header.Get("Authorization")
		writeJSON(w, 200, `{"ok":true}`)
	}))
	defer srv.Close()
	t.Setenv("VINOC_KEY_SID", "SKENV")
	t.Setenv("VINOC_KEY_SECRET", "envsecret")
	t.Setenv("VINOC_BASE_URL", srv.URL+"/")
	t.Setenv("VINOC_COMPANY_ID", "ACENV")
	c, err := NewClient()
	if err != nil {
		t.Fatal(err)
	}
	if c.CompanyID != "ACENV" || c.BaseURL() != srv.URL {
		t.Fatalf("company=%q base=%q", c.CompanyID, c.BaseURL())
	}
	if _, err := c.Raw(context.Background(), "GET", "/x", nil); err != nil {
		t.Fatal(err)
	}
	if gotAuth != "Basic "+base64.StdEncoding.EncodeToString([]byte("SKENV:envsecret")) {
		t.Fatalf("Authorization = %q", gotAuth)
	}
}

func TestDefaultsAndBaseURL(t *testing.T) {
	t.Setenv("VINOC_BASE_URL", "")
	c, err := NewClient(WithAPIKey("a", "b"))
	if err != nil {
		t.Fatal(err)
	}
	if c.BaseURL() != "https://omni.vinoc.mx/api/v1" {
		t.Fatalf("base = %q", c.BaseURL())
	}
	c2, _ := NewClient(WithAPIKey("a", "b"), WithBaseURL("https://example.test/api/v1///"))
	if c2.BaseURL() != "https://example.test/api/v1" {
		t.Fatalf("base = %q", c2.BaseURL())
	}
	if c.cfg.timeout.Seconds() != 30 || c.cfg.maxRetries != 3 || c.cfg.maxRetryDelay.Seconds() != 30 || !c.cfg.autoIdem {
		t.Fatalf("defaults wrong: %+v", c.cfg)
	}
}

func TestUserAgentSuffix(t *testing.T) {
	var ua string
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		ua = r.Header.Get("User-Agent")
		writeJSON(w, 200, `{"data":[]}`)
	},
		WithUserAgentSuffix("MyApp/1.2"))
	if _, err := Result(h.c.API.NumbersAPI.NumbersList(context.Background(), testAC).Execute()); err != nil {
		t.Fatal(err)
	}
	if ua != "vinoc-omni-go/"+Version+" MyApp/1.2" {
		t.Fatalf("UA = %q", ua)
	}
}

func TestSendSMSBodyAndIdempotencyKeyHeader(t *testing.T) {
	var key, ct, method, path string
	var body map[string]any
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		key, ct, method, path = r.Header.Get("Idempotency-Key"), r.Header.Get("Content-Type"), r.Method, r.URL.Path
		b, _ := io.ReadAll(r.Body)
		_ = json.Unmarshal(b, &body)
		w.Header().Set("Idempotent-Replayed", "true")
		writeJSON(w, 202, `{"message_id":"SM1"}`)
	})
	msg := generated.NewSendMessageBody("hola", "+5215522222222")
	resp, err := h.c.API.MessagesAPI.MessagesSend(context.Background(), testAC).SendMessageBody(*msg).IdempotencyKey(NewIdempotencyKey()).Execute()
	if err := Check(resp, err); err != nil {
		t.Fatal(err)
	}
	if method != "POST" || path != "/companies/"+testAC+"/messages" || !strings.HasPrefix(ct, "application/json") {
		t.Fatalf("%s %s %s", method, path, ct)
	}
	if body["body"] != "hola" || body["to"] != "+5215522222222" {
		t.Fatalf("body = %v", body)
	}
	if !uuidRe.MatchString(key) {
		t.Fatalf("Idempotency-Key = %q", key)
	}
	if !IsReplayed(resp) {
		t.Fatal("Idempotent-Replayed not reachable")
	}
}

func TestGeneratedSendWithoutKeyGetsAutoKeyStableAcrossRetries(t *testing.T) {
	var keys []string
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		keys = append(keys, r.Header.Get("Idempotency-Key"))
		if len(keys) == 1 {
			writeJSON(w, 503, `{}`)
			return
		}
		writeJSON(w, 202, `{}`)
	})
	msg := generated.NewSendMessageBody("hi", "+5215522222222")
	resp, err := h.c.API.MessagesAPI.MessagesSend(context.Background(), testAC).SendMessageBody(*msg).Execute()
	if err := Check(resp, err); err != nil {
		t.Fatal(err)
	}
	if len(keys) != 2 || !uuidRe.MatchString(keys[0]) || keys[0] != keys[1] {
		t.Fatalf("keys = %v", keys)
	}
}

func TestIdempotencyKeyRules(t *testing.T) {
	var keys []string
	handler := func(w http.ResponseWriter, r *http.Request) {
		keys = append(keys, r.Header.Get("Idempotency-Key"))
		writeJSON(w, 200, `{}`)
	}
	ctx := context.Background()
	msg := *generated.NewSendMessageBody("x", "+5215522222222")

	t.Run("user key via generated setter wins", func(t *testing.T) {
		keys = nil
		h := newHarness(t, handler)
		if err := Check(h.c.API.MessagesAPI.MessagesSend(ctx, testAC).SendMessageBody(msg).IdempotencyKey("my-key-0001").Execute()); err != nil {
			t.Fatal(err)
		}
		if keys[0] != "my-key-0001" {
			t.Fatalf("keys = %v", keys)
		}
	})
	t.Run("user key via context wins", func(t *testing.T) {
		keys = nil
		h := newHarness(t, handler)
		if err := h.c.Do(WithIdempotencyKey(ctx, "ctx-key-0001"), "POST", "/x", nil, nil); err != nil {
			t.Fatal(err)
		}
		if keys[0] != "ctx-key-0001" {
			t.Fatalf("keys = %v", keys)
		}
	})
	t.Run("user key via Do wins", func(t *testing.T) {
		keys = nil
		h := newHarness(t, handler)
		if err := h.c.Do(ctx, "POST", "/x", &RawOptions{Body: map[string]any{"a": 1}, IdempotencyKey: "raw-key-0001"}, nil); err != nil {
			t.Fatal(err)
		}
		if keys[0] != "raw-key-0001" {
			t.Fatalf("keys = %v", keys)
		}
	})
	t.Run("auto key on by default", func(t *testing.T) {
		keys = nil
		h := newHarness(t, handler)
		if err := h.c.Do(ctx, "POST", "/x", nil, nil); err != nil {
			t.Fatal(err)
		}
		if !uuidRe.MatchString(keys[0]) {
			t.Fatalf("keys = %v", keys)
		}
	})
	t.Run("auto key off", func(t *testing.T) {
		keys = nil
		h := newHarness(t, handler, WithAutoIdempotencyKey(false))
		if err := h.c.Do(ctx, "POST", "/x", nil, nil); err != nil {
			t.Fatal(err)
		}
		if keys[0] != "" {
			t.Fatalf("keys = %v", keys)
		}
	})
	t.Run("GET gets no key", func(t *testing.T) {
		keys = nil
		h := newHarness(t, handler)
		if _, err := h.c.Raw(ctx, "GET", "/x", nil); err != nil {
			t.Fatal(err)
		}
		if keys[0] != "" {
			t.Fatalf("keys = %v", keys)
		}
	})
	t.Run("keys are unique per call", func(t *testing.T) {
		keys = nil
		h := newHarness(t, handler)
		_ = h.c.Do(ctx, "POST", "/x", nil, nil)
		_ = h.c.Do(ctx, "POST", "/x", nil, nil)
		if keys[0] == keys[1] || !uuidRe.MatchString(keys[0]) {
			t.Fatalf("keys = %v", keys)
		}
	})
}

func TestNewIdempotencyKeyFormat(t *testing.T) {
	re := regexp.MustCompile(`^[A-Za-z0-9\-_.:]{8,128}$`)
	seen := map[string]bool{}
	for i := 0; i < 50; i++ {
		k := NewIdempotencyKey()
		if !re.MatchString(k) || !uuidRe.MatchString(k) || seen[k] {
			t.Fatalf("bad key %q", k)
		}
		seen[k] = true
	}
}

func TestDoQueryBodyHeadersAndDecode(t *testing.T) {
	var gotQ, gotCT, gotX string
	var gotBody map[string]any
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		gotQ, gotCT, gotX = r.URL.RawQuery, r.Header.Get("Content-Type"), r.Header.Get("X-Custom")
		b, _ := io.ReadAll(r.Body)
		_ = json.Unmarshal(b, &gotBody)
		w.Header().Set("X-Seen", "yes")
		writeJSON(w, 201, `{"id":"N1","n":3}`)
	})
	var hdr http.Header
	var out struct {
		ID string `json:"id"`
	}
	err := h.c.Do(context.Background(), "post", "/things:do", &RawOptions{
		Query: map[string][]string{"a": {"1"}}, Body: map[string]any{"k": "v"},
		Headers: http.Header{"x-custom": {"1"}}, ResponseHeader: &hdr,
	}, &out)
	if err != nil {
		t.Fatal(err)
	}
	if gotQ != "a=1" || gotCT != "application/json" || gotX != "1" || gotBody["k"] != "v" || out.ID != "N1" || hdr.Get("X-Seen") != "yes" {
		t.Fatalf("q=%q ct=%q x=%q body=%v out=%+v hdr=%v", gotQ, gotCT, gotX, gotBody, out, hdr)
	}
	got, err := h.c.Raw(context.Background(), "GET", "/y", nil)
	if err != nil || got.(map[string]any)["id"] != "N1" {
		t.Fatalf("raw = %v %v", got, err)
	}
}

func TestDoEmptyBody(t *testing.T) {
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) { w.WriteHeader(204) })
	v, err := h.c.Raw(context.Background(), "DELETE", "/z", nil)
	if err != nil || v != nil {
		t.Fatalf("%v %v", v, err)
	}
}

func TestCredentialsNotSentToOtherHosts(t *testing.T) {
	var otherAuth string
	other := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		otherAuth = r.Header.Get("Authorization")
		writeJSON(w, 200, `{}`)
	}))
	defer other.Close()
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		http.Redirect(w, r, other.URL+"/landing", http.StatusFound)
	})
	if _, err := h.c.Raw(context.Background(), "GET", "/x", nil); err != nil {
		t.Fatal(err)
	}
	if otherAuth != "" {
		t.Fatalf("credentials leaked to another host: %q", otherAuth)
	}
}

func TestSecretsNeverPrintedOrLogged(t *testing.T) {
	var logBuf strings.Builder
	logger := newTestLogger(&logBuf)
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path == "/bad" {
			writeJSON(w, 401, `{"error":{"code":"unauthorized","message":"Bad credentials."}}`)
			return
		}
		writeJSON(w, 200, `{}`)
	}, WithLogger(logger))
	_, _ = h.c.Raw(context.Background(), "GET", "/ok", nil)
	err := h.c.Do(context.Background(), "POST", "/bad", &RawOptions{Body: map[string]any{"pw": "body-secret-xyz"}}, nil)
	if err == nil {
		t.Fatal("expected 401")
	}
	basic := base64.StdEncoding.EncodeToString([]byte(testSID + ":" + testSecret))
	logs := logBuf.String()
	if !strings.Contains(logs, "vinoc request") {
		t.Fatalf("expected debug logs, got %q", logs)
	}
	bearer, _ := NewClient(WithBearerToken("tok_fake_ABC"), WithBaseURL(h.srv.URL))
	printed := []string{
		fmt.Sprintf("%v|%+v|%#v|%s", h.c, h.c, h.c, h.c), fmt.Sprintf("%v|%+v|%#v", *h.c, h.c.cfg, h.c.hc.Transport),
		fmt.Sprintf("%v|%+v|%#v|%s", bearer, bearer, bearer, bearer.cfg), fmt.Sprint(err), fmt.Sprintf("%+v", err), logs,
	}
	for _, s := range printed {
		for _, bad := range []string{testSecret, basic, "tok_fake_ABC", "body-secret-xyz", "Authorization"} {
			if strings.Contains(s, bad) {
				t.Fatalf("%q leaked in %q", bad, s)
			}
		}
	}
	if !strings.Contains(h.c.String(), "***") {
		t.Fatal("String() should show ***")
	}
	b, _ := json.Marshal(h.c.cfg.secret)
	if string(b) != `"***"` {
		t.Fatalf("json = %s", b)
	}
}

func TestHTTPClientOptionIsUsedUnderneath(t *testing.T) {
	used := false
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) { writeJSON(w, 200, `{}`) },
		WithHTTPClient(&http.Client{Transport: roundTripFunc(func(r *http.Request) (*http.Response, error) {
			used = true
			return http.DefaultTransport.RoundTrip(r)
		})}))
	if _, err := h.c.Raw(context.Background(), "GET", "/x", nil); err != nil || !used {
		t.Fatalf("used=%v err=%v", used, err)
	}
}

type roundTripFunc func(*http.Request) (*http.Response, error)

func (f roundTripFunc) RoundTrip(r *http.Request) (*http.Response, error) { return f(r) }

func TestVersionMatchesVersionFile(t *testing.T) {
	b, err := os.ReadFile("../VERSION")
	if err != nil {
		t.Fatal(err)
	}
	if strings.TrimSpace(string(b)) != Version {
		t.Fatalf("VERSION file %q != Version %q", strings.TrimSpace(string(b)), Version)
	}
	if userAgentBase != "vinoc-omni-go/"+Version {
		t.Fatalf("UA base = %q", userAgentBase)
	}
}

func TestClaveCheckRoundTripAutoIdempotencyKey(t *testing.T) {
	var gotMethod, gotPath, gotKey, gotBody string
	h := newHarness(t, func(w http.ResponseWriter, r *http.Request) {
		b, _ := io.ReadAll(r.Body)
		gotMethod, gotPath, gotKey, gotBody = r.Method, r.URL.Path, r.Header.Get("Idempotency-Key"), string(b)
		writeJSON(w, 200, `{"id":"VR1","status":"approved","valid":true,"verification_status":"approved","attempts_left":4}`)
	})
	res, err := Result(h.c.API.OmniClaveAPI.VerificationCheck(context.Background(), testAC, "VR1").
		VerificationCheckBody(*generated.NewVerificationCheckBody("123456")).Execute())
	if err != nil {
		t.Fatal(err)
	}
	if !res.Valid || res.AttemptsLeft != 4 {
		t.Fatalf("result = %+v", res)
	}
	if gotMethod != "POST" || gotPath != "/companies/"+testAC+"/verifications/VR1:check" {
		t.Fatalf("request = %s %s", gotMethod, gotPath)
	}
	if !uuidRe.MatchString(gotKey) {
		t.Fatalf("Idempotency-Key = %q", gotKey)
	}
	if strings.TrimSpace(gotBody) != `{"code":"123456"}` {
		t.Fatalf("body = %q", gotBody)
	}
	// Every new tag is reachable from the generated client without hand-written code.
	if h.c.API.CallsAPI == nil || h.c.API.FlowsAPI == nil || h.c.API.OmniVeloAPI == nil || h.c.API.ShortLinksAPI == nil {
		t.Fatal("missing generated API service")
	}
}
