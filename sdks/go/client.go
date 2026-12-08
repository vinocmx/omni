// Package omni is the official Go SDK of Vinoc Omni.
//
// The typed operations live in the generated package (client.API); this package adds what every SDK shares:
// authentication, retries with backoff, automatic Idempotency-Key, typed errors, pagination, webhook
// verification and the OTP long-poll helper.
package omni

import (
	"bytes"
	"context"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/url"
	"os"
	"strings"
	"time"

	"github.com/vinocmx/omni/sdks/go/generated"
)

// DefaultBaseURL is the spec's servers[0].url.
const DefaultBaseURL = "https://omni.vinoc.mx/api/v1"

// Defaults from the SDK contract.
const (
	DefaultTimeout        = 30 * time.Second
	DefaultConnectTimeout = 10 * time.Second
	DefaultMaxRetries     = 3
	DefaultMaxRetryDelay  = 30 * time.Second
)

// secret never prints: %v, %s, %+v, %#v, JSON and slog all show ***.
type secret string

func (s secret) reveal() string               { return string(s) }
func (s secret) String() string               { return "***" }
func (s secret) GoString() string             { return `"***"` }
func (s secret) Format(f fmt.State, _ rune)   { _, _ = io.WriteString(f, "***") }
func (s secret) MarshalJSON() ([]byte, error) { return []byte(`"***"`), nil }
func (s secret) MarshalText() ([]byte, error) { return []byte("***"), nil }
func (s secret) LogValue() slog.Value         { return slog.StringValue("***") }

type config struct {
	sid            string
	secret         secret
	bearer         secret
	baseURL        string
	companyID      string
	timeout        time.Duration
	connectTimeout time.Duration
	maxRetries     int
	maxRetryDelay  time.Duration
	httpClient     *http.Client
	logger         *slog.Logger
	uaSuffix       string
	autoIdem       bool

	sleep  func(ctx context.Context, d time.Duration) error
	jitter func() float64
	now    func() time.Time
}

// String and GoString hide credentials.
func (c config) String() string {
	return fmt.Sprintf("omni.Options{baseURL: %s, apiKey: %s, bearerToken: %s}", c.baseURL, mask(c.sid != "" || c.secret != ""), mask(c.bearer != ""))
}

// GoString hides credentials.
func (c config) GoString() string { return c.String() }

func mask(set bool) string {
	if set {
		return "***"
	}
	return "<none>"
}

// Option configures NewClient.
type Option func(*config)

// WithAPIKey authenticates with HTTP Basic (sid is the key id, e.g. "SK...", secret its secret).
func WithAPIKey(sid, secret_ string) Option {
	return func(c *config) { c.sid, c.secret = sid, secret(secret_) }
}

// WithBearerToken authenticates with "Authorization: Bearer <token>". Exclusive with WithAPIKey.
func WithBearerToken(token string) Option { return func(c *config) { c.bearer = secret(token) } }

// WithBaseURL overrides the base URL (default https://omni.vinoc.mx/api/v1; also VINOC_BASE_URL).
func WithBaseURL(u string) Option { return func(c *config) { c.baseURL = u } }

// WithCompanyID sets Client.CompanyID (default: VINOC_COMPANY_ID).
func WithCompanyID(id string) Option { return func(c *config) { c.companyID = id } }

// WithTimeout sets the timeout of each HTTP attempt (default 30 s). 0 disables it.
func WithTimeout(d time.Duration) Option { return func(c *config) { c.timeout = d } }

// WithConnectTimeout sets the dial timeout of the default transport (default 10 s). Ignored with WithHTTPClient.
func WithConnectTimeout(d time.Duration) Option { return func(c *config) { c.connectTimeout = d } }

// WithMaxRetries sets the retries after the first attempt (default 3; 0 disables retrying).
func WithMaxRetries(n int) Option { return func(c *config) { c.maxRetries = n } }

// WithMaxRetryDelay caps every retry delay, Retry-After included (default 30 s).
func WithMaxRetryDelay(d time.Duration) Option { return func(c *config) { c.maxRetryDelay = d } }

// WithHTTPClient uses the transport (proxy, TLS, tracing...) of hc underneath the SDK transport.
func WithHTTPClient(hc *http.Client) Option { return func(c *config) { c.httpClient = hc } }

// WithLogger logs requests at debug level (method, path, status, attempt, delay). Credentials, headers, query
// strings and bodies are never logged.
func WithLogger(l *slog.Logger) Option { return func(c *config) { c.logger = l } }

// WithUserAgentSuffix appends an application name: "vinoc-omni-go/1.3.0 MyApp/1.2".
func WithUserAgentSuffix(s string) Option { return func(c *config) { c.uaSuffix = s } }

// WithAutoIdempotencyKey turns the automatic Idempotency-Key on POSTs on (default) or off.
func WithAutoIdempotencyKey(on bool) Option { return func(c *config) { c.autoIdem = on } }

// Client is the Vinoc Omni client. Create it with NewClient; it is safe for concurrent use.
type Client struct {
	// API is the generated client: every operation of the spec is reachable here, for example
	// c.API.MessagesAPI.MessagesSend(ctx, ac).SendMessageBody(body).Execute(). Retries, auth, User-Agent and the
	// Idempotency-Key come from the transport underneath, so all of them benefit; pass errors through AsError.
	API *generated.APIClient
	// CompanyID is VINOC_COMPANY_ID (or WithCompanyID): a convenience for the `ac` path parameter.
	CompanyID string

	baseURL string
	ua      string
	hc      *http.Client
	cfg     *config
	now     func() time.Time
}

// ErrMissingCredentials is returned by NewClient when no credentials were given.
var ErrMissingCredentials = errors.New("omni: no credentials: use WithAPIKey, WithBearerToken or set VINOC_KEY_SID and VINOC_KEY_SECRET")

// NewClient builds a client. Credentials come from WithAPIKey / WithBearerToken (exactly one) or, when neither is
// given, from VINOC_KEY_SID + VINOC_KEY_SECRET. VINOC_BASE_URL overrides the default base URL.
func NewClient(opts ...Option) (*Client, error) {
	c := &config{
		timeout:        DefaultTimeout,
		connectTimeout: DefaultConnectTimeout,
		maxRetries:     DefaultMaxRetries,
		maxRetryDelay:  DefaultMaxRetryDelay,
		autoIdem:       true,
	}
	for _, o := range opts {
		o(c)
	}
	if c.sid == "" && c.secret == "" && c.bearer == "" {
		c.sid, c.secret = os.Getenv("VINOC_KEY_SID"), secret(os.Getenv("VINOC_KEY_SECRET"))
	}
	hasKey := c.sid != "" || c.secret != ""
	switch {
	case hasKey && c.bearer != "":
		return nil, errors.New("omni: use either an API key or a bearer token, not both")
	case !hasKey && c.bearer == "":
		return nil, ErrMissingCredentials
	case hasKey && (c.sid == "" || c.secret == ""):
		return nil, errors.New("omni: the API key needs both the sid and the secret")
	}
	if c.baseURL == "" {
		c.baseURL = os.Getenv("VINOC_BASE_URL")
	}
	if c.baseURL == "" {
		c.baseURL = DefaultBaseURL
	}
	c.baseURL = strings.TrimRight(c.baseURL, "/")
	u, err := url.Parse(c.baseURL)
	if err != nil || u.Scheme == "" || u.Host == "" {
		return nil, fmt.Errorf("omni: invalid base URL %q", c.baseURL)
	}
	if c.companyID == "" {
		c.companyID = os.Getenv("VINOC_COMPANY_ID")
	}
	if c.maxRetries < 0 {
		c.maxRetries = 0
	}
	if c.sleep == nil {
		c.sleep = sleepCtx
	}
	if c.jitter == nil {
		c.jitter = defaultJitter
	}
	if c.now == nil {
		c.now = time.Now
	}

	var authHeader secret
	if c.bearer != "" {
		authHeader = secret("Bearer " + c.bearer.reveal())
	} else {
		authHeader = secret("Basic " + base64.StdEncoding.EncodeToString([]byte(c.sid+":"+c.secret.reveal())))
	}
	ua := userAgentBase
	if s := strings.TrimSpace(c.uaSuffix); s != "" {
		ua += " " + s
	}

	var base http.RoundTripper
	hc := &http.Client{}
	if c.httpClient != nil {
		base = c.httpClient.Transport
		hc.CheckRedirect, hc.Jar, hc.Timeout = c.httpClient.CheckRedirect, c.httpClient.Jar, c.httpClient.Timeout
	}
	if base == nil {
		dt := http.DefaultTransport.(*http.Transport).Clone()
		dt.DialContext = (&net.Dialer{Timeout: c.connectTimeout, KeepAlive: 30 * time.Second}).DialContext
		base = dt
	}
	tr := &transport{
		base: base, host: u.Host, auth: authHeader, userAgent: ua,
		timeout: c.timeout, maxRetries: c.maxRetries, maxRetryDelay: c.maxRetryDelay,
		autoIdem: c.autoIdem, logger: c.logger, sleep: c.sleep, jitter: c.jitter, now: c.now,
	}
	hc.Transport = tr

	gc := generated.NewConfiguration()
	gc.Servers = generated.ServerConfigurations{{URL: c.baseURL, Description: "configured base URL"}}
	gc.UserAgent = ua
	gc.HTTPClient = hc

	return &Client{
		API: generated.NewAPIClient(gc), CompanyID: c.companyID,
		baseURL: c.baseURL, ua: ua, hc: hc, cfg: c, now: c.now,
	}, nil
}

// BaseURL is the effective base URL (no trailing slash).
func (c *Client) BaseURL() string { return c.baseURL }

// UserAgent is the User-Agent sent on every request.
func (c *Client) UserAgent() string { return c.ua }

// HTTPClient is the *http.Client with the SDK transport (auth, retries, idempotency), for custom requests.
func (c *Client) HTTPClient() *http.Client { return c.hc }

// String never shows credentials.
func (c *Client) String() string {
	return fmt.Sprintf("omni.Client{baseURL: %s, userAgent: %q, credentials: ***}", c.baseURL, c.ua)
}

// GoString never shows credentials.
func (c *Client) GoString() string { return c.String() }

// RawOptions describes a request for Do / Raw.
type RawOptions struct {
	Query          url.Values
	Body           any // marshalled as JSON; json.RawMessage and []byte are sent as they are
	Headers        http.Header
	IdempotencyKey string        // overrides the automatic key
	Timeout        time.Duration // per attempt; 0 uses the client's
	ResponseHeader *http.Header  // when set, receives the response headers (for example Idempotent-Replayed)
}

// maxResponseBytes bounds what Do reads into memory.
const maxResponseBytes = 64 << 20

// Do sends a request through the same transport as the generated client (auth, retries, idempotency, User-Agent)
// and decodes the JSON answer into out (nil to discard it). path is relative to the base URL, for example
// "/companies/AC.../numbers". Non-2xx answers return the typed errors.
func (c *Client) Do(ctx context.Context, method, path string, o *RawOptions, out any) error {
	if o == nil {
		o = &RawOptions{}
	}
	var body io.Reader
	hdr := http.Header{}
	switch b := o.Body.(type) {
	case nil:
	case json.RawMessage:
		body = bytes.NewReader(b)
	case []byte:
		body = bytes.NewReader(b)
	default:
		buf, err := json.Marshal(b)
		if err != nil {
			return fmt.Errorf("omni: encoding request body: %w", err)
		}
		body = bytes.NewReader(buf)
	}
	if body != nil {
		hdr.Set("Content-Type", "application/json")
	}
	for k, vs := range o.Headers {
		hdr[http.CanonicalHeaderKey(k)] = vs
	}
	if o.IdempotencyKey != "" {
		hdr.Set("Idempotency-Key", o.IdempotencyKey)
	}
	if o.Timeout > 0 {
		ctx = context.WithValue(ctx, ctxKeyTimeout, o.Timeout)
	}
	u := c.baseURL + "/" + strings.TrimLeft(path, "/")
	req, err := http.NewRequestWithContext(ctx, strings.ToUpper(method), u, body)
	if err != nil {
		return fmt.Errorf("omni: building request: %w", err)
	}
	req.Header = hdr
	if len(o.Query) > 0 {
		req.URL.RawQuery = o.Query.Encode()
	}
	resp, err := c.hc.Do(req)
	if err != nil {
		return unwrapURLError(err)
	}
	defer resp.Body.Close()
	data, err := io.ReadAll(io.LimitReader(resp.Body, maxResponseBytes))
	if err != nil {
		var te *TimeoutError
		if errors.As(err, &te) {
			return te
		}
		return &ConnectionError{Err: err}
	}
	if o.ResponseHeader != nil {
		*o.ResponseHeader = resp.Header.Clone()
	}
	if resp.StatusCode >= 300 {
		return newAPIError(resp.StatusCode, resp.Header, data)
	}
	if out == nil || len(bytes.TrimSpace(data)) == 0 {
		return nil
	}
	if err := json.Unmarshal(data, out); err != nil {
		return fmt.Errorf("omni: decoding response: %w", err)
	}
	return nil
}

// Raw is Do that returns the decoded JSON as any (map[string]any, []any, ...), nil for an empty body.
func (c *Client) Raw(ctx context.Context, method, path string, o *RawOptions) (any, error) {
	var out any
	if err := c.Do(ctx, method, path, o, &out); err != nil {
		return nil, err
	}
	return out, nil
}

// unwrapURLError turns the *url.Error of http.Client into our typed error (or the caller's context error).
func unwrapURLError(err error) error {
	var ue *url.Error
	if errors.As(err, &ue) {
		var te *TimeoutError
		var ce *ConnectionError
		switch {
		case errors.As(ue.Err, &te):
			return te
		case errors.As(ue.Err, &ce):
			return ce
		}
		if ue.Timeout() && !errors.Is(ue.Err, context.Canceled) && !errors.Is(ue.Err, context.DeadlineExceeded) {
			return &TimeoutError{Message: "http client timeout", Err: ue.Err}
		}
		return ue.Err
	}
	return err
}
