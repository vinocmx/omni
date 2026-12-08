# Vinoc Omni Go SDK

Official Go SDK for the [Vinoc Omni](https://omni.vinoc.mx) API: SMS, numbers, lookups, verification and webhooks.
It combines a **generated typed client** for every operation (`generated/`) with a small hand-written layer: authentication,
retries, automatic idempotency keys, typed errors, pagination, webhook verification and an OTP long-poll helper.

Requires Go 1.23 or newer. The only dependency besides the standard library is `gopkg.in/validator.v2` (used by the generated code).

## Install

```sh
go get github.com/vinocmx/omni/sdks/go@v1.3.0
```

This module lives in the `sdks/go` subdirectory of the repository, so its release tags are `sdks/go/vX.Y.Z`
(for example `sdks/go/v1.3.0`); `go get ...@v1.3.0` resolves them for you.

```go
import (
    omni "github.com/vinocmx/omni/sdks/go"
    "github.com/vinocmx/omni/sdks/go/generated"
)
```

## Quickstart

```go
ctx := context.Background()

// Credentials from VINOC_KEY_SID / VINOC_KEY_SECRET, company from VINOC_COMPANY_ID.
client, err := omni.NewClient()
if err != nil { log.Fatal(err) }
ac := client.CompanyID

// Send an SMS. The SDK adds an Idempotency-Key (stable across retries); .IdempotencyKey(k) overrides it.
body := generated.NewSendMessageBody("Your code is 123456", "+5215522222222")
resp, err := client.API.MessagesAPI.MessagesSend(ctx, ac).
    SendMessageBody(*body).Execute()
if err = omni.Check(resp, err); err != nil { log.Fatal(err) }

// Buy a number.
avail, err := omni.Result(client.API.NumbersAPI.NumbersAvailable(ctx, ac).Country("MX").Limit(5).Execute())
if err != nil { log.Fatal(err) }
bought, err := omni.Result(client.API.NumbersAPI.NumbersPurchase(ctx, ac).
    PurchaseBody(*generated.NewPurchaseBody(avail.Data[0].E164)).Execute())

// Lookup.
res, err := omni.Result(client.API.LookupsAPI.LookupsGet(ctx, "+5215522222222").Execute())

// Verify a webhook (raw body!).
event, err := omni.ConstructEvent(secret, rawBody, r.Header.Get(omni.SignatureHeader))
```

Every operation of the spec is reachable as `client.API.<Tag>API.<Operation>(...)`: when the spec grows and the SDK is
regenerated, new operations appear without any hand-written code. Complete programs are in [`examples/`](examples).

## Authentication

```go
omni.NewClient(omni.WithAPIKey("SK...", "secret"))   // HTTP Basic
omni.NewClient(omni.WithBearerToken("token"))         // Bearer
omni.NewClient()                                      // VINOC_KEY_SID + VINOC_KEY_SECRET
```

Exactly one of key or token. Credentials are only sent to the configured base URL host (never to a redirect target), and they
never appear in `fmt` output of the client or its options, in errors or in logs.

## Configuration

| Option | Default | Environment |
|---|---|---|
| `WithBaseURL(u)` | `https://omni.vinoc.mx/api/v1` | `VINOC_BASE_URL` |
| `WithCompanyID(id)` -> `client.CompanyID` | | `VINOC_COMPANY_ID` |
| `WithTimeout(d)` per HTTP attempt | 30 s | |
| `WithConnectTimeout(d)` | 10 s | |
| `WithMaxRetries(n)` (0 disables) | 3 | |
| `WithMaxRetryDelay(d)` | 30 s | |
| `WithAutoIdempotencyKey(bool)` | true | |
| `WithUserAgentSuffix("MyApp/1.2")` | `vinoc-omni-go/1.3.0 MyApp/1.2` | |
| `WithHTTPClient(hc)` (proxy, TLS, tracing underneath) | | |
| `WithLogger(*slog.Logger)` debug logs without secrets, headers or bodies | off | |

## Retries

Installed in the `http.RoundTripper` under the generated client, so every call benefits. Retried: 429, 500, 502, 503, 504
and network errors/timeouts. A 429 is always retried; 5xx and network errors only when the request is safe to repeat
(GET/HEAD/PUT/DELETE/OPTIONS, or any request that carries an `Idempotency-Key`). The delay is `Retry-After` (seconds or
HTTP date, capped at the max delay) or exponential backoff with full jitter. The same `Idempotency-Key` is sent on every attempt.

## Idempotency

Every POST (generated calls and `Do`/`Raw`) gets an automatic UUID v4 `Idempotency-Key`
unless you pass one: `RawOptions.IdempotencyKey`, `omni.WithIdempotencyKey(ctx, key)` or the generated builder's
`.IdempotencyKey(key)`. `omni.IsReplayed(resp)` tells whether the answer was a replay (`Idempotent-Replayed: true`).

## Pagination

```go
// Any generated list that answers *generated.ObjectPage:
for item, err := range omni.PaginateObjects(ctx, func(ctx context.Context, cursor string) (*generated.ObjectPage, *http.Response, error) {
    req := client.API.NumbersAPI.NumbersList(ctx, ac).Limit(50)
    if cursor != "" { req = req.Cursor(cursor) }
    return req.Execute()
}, omni.WithMaxItems(500)) {
    if err != nil { return err }
    fmt.Println(item)
}

// Fully generic: omni.Paginate / omni.Pages over your own fetch func, or client.PaginateRaw(ctx, path, query).
```

Iteration is lazy, stops when `next_cursor` is empty, never loops on a repeated cursor and supports `WithMaxItems`.

## Errors

Generated calls report non-2xx answers as `*generated.GenericOpenAPIError`; convert them with `omni.AsError(err, resp)` or
wrap the call with `omni.Result(...)` / `omni.Check(...)`. Calls through `Do`/`Raw` return typed errors directly.

```go
_, err := omni.Result(client.API.NumbersAPI.NumbersList(ctx, ac).Execute())

var rl *omni.RateLimitError
var bal *omni.InsufficientBalanceError
var api *omni.APIError // matches every HTTP error below
switch {
case errors.As(err, &rl):  time.Sleep(rl.RetryAfter)
case errors.As(err, &bal): fmt.Println("top up:", bal.TopUp)
case errors.As(err, &api): fmt.Println(api.Status, api.Code, api.RequestID)
}
```

`IdempotencyError`, `InsufficientBalanceError`, `ValidationError` (`Fields`), `BadRequestError`, `AuthenticationError`,
`PermissionError`, `NotFoundError`, `ConflictError`, `RateLimitError`, `ServerError` all embed `*APIError`
(`Status`, `Code`, `Message`, `Details`, `RequestID`, `RetryAfter`, `Headers`). `ConnectionError`, `TimeoutError` and
`WebhookSignatureError` cover the rest; `errors.Is(err, omni.ErrVinoc)` matches any SDK error.

## New in 1.1: Clave, short links, flows, calls, masking

Every resource of the public spec is a generated API on the client; 1.1 adds these tags:

| Resource | Accessor |
|---|---|
| Omni Clave (verification, OTP) | `API.OmniClaveAPI` |
| Short links | `API.ShortLinksAPI` |
| Omni Velo (number masking) | `API.OmniVeloAPI` |
| Flows (Cauce) | `API.FlowsAPI` |
| Calls | `API.CallsAPI` |
| OAuth (client registration, token, revoke) | `API.OAuthAPI` |

Every generated class is also reachable by name through `client.api(...)`. Lists take `limit`
from 1 to 200 (default 50; a larger value is clamped). Zero, negative or non-numeric values answer `400 invalid_limit`, raised as the usual
bad-request error with `code == "invalid_limit"`. Continue with `next_cursor` (the pagination helpers do it for you). Runnable files:
the `clave`, `short-link` and `events` examples in `examples/`.

```go
v, err := omni.Result(client.API.OmniClaveAPI.VerificationsCreate(ctx, ac).VerificationCreate(*generated.NewVerificationCreate("+5215512345678")).Execute())
res, err := omni.Result(client.API.OmniClaveAPI.VerificationCheck(ctx, ac, v.Id).VerificationCheckBody(*generated.NewVerificationCheckBody("123456")).Execute()) // res.Valid
link, err := omni.Result(client.API.ShortLinksAPI.ShortLinksCreate(ctx, ac).CreateShortLinkBody(*generated.NewCreateShortLinkBody("https://example.com/offer")).Execute()) // link.ShortUrl
```

## Webhooks

```go
event, err := omni.ConstructEvent(secret, rawBody, r.Header.Get(omni.SignatureHeader)) // verify + decode
err = omni.VerifyWebhook(secret, rawBody, header, omni.WebhookTolerance(2*time.Minute))
ok := omni.IsValidWebhook(secret, rawBody, header)
header := omni.SignWebhook(secret, rawBody, time.Now()) // tests / local simulators
```

Always pass the **raw** body bytes. Header `X-Vinoc-Signature: t=<unix>,v1=<hex>`; any `v1` may match (secret rotation);
default tolerance 300 s. Failures are `*omni.WebhookSignatureError` with `Reason` `malformed`, `expired` or `mismatch`.

## OTP long poll

```go
code, err := client.WaitForCode(ctx, ac, "+5215511111111", omni.WaitTimeout(90*time.Second))
msg, err := client.WaitForMessage(ctx, ac, pn, omni.WaitMatchBody(regexp.MustCompile(`Acme`)), omni.WaitSince(lastID))
```

Built on `GET /companies/{ac}/numbers/{pn}/messages:wait`, looping until the overall timeout (default 120 s, each request holds
at most 25 s). Non-matching messages are skipped without being seen twice. On timeout the error is `*omni.TimeoutError`.

## Raw requests

`client.Do(ctx, "POST", "/path", &omni.RawOptions{Body: ...}, &out)` and `client.Raw(...)` go through the same transport
(auth, retries, idempotency, typed errors): use them for endpoints newer than this SDK.

## Regeneration

`generated/` is produced by `make sdk-go` from `openapi/omni-public.json`; do not edit it. Hand-written code lives at the
module root. Tests: `sh sdks/scripts/sdks.sh test go` (runs in Docker).
