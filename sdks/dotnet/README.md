# Vinoc Omni for .NET

Official .NET SDK for the [Vinoc Omni](https://omni.vinoc.mx) API: send SMS, buy numbers, look up numbers, verify
OTPs and receive signed webhooks. Targets .NET 8. Retries, idempotency keys, typed errors and pagination are built in.

[Español (México)](README.es-MX.md)

## Install

```sh
dotnet add package Vinoc.Omni
```

## Quickstart

```csharp
using Vinoc.Omni;
using Vinoc.Omni.Generated.Model;

using var client = new VinocClient(new VinocClientOptions
{
    ApiKey = new("SKxxxxxxxxxxxx", "your-key-secret"),
});

// Send an SMS. An Idempotency-Key is added for you and reused on every retry, so it never sends twice.
await client.Messages.MessagesSendAsync("AC123",
    new SendMessageBody(body: "Hola desde Vinoc Omni", to: "+5215512345678"));

// Search and buy a number.
var available = await client.Numbers.NumbersAvailableAsync("AC123", country: "MX", limit: 5);
await client.Numbers.NumbersPurchaseAsync("AC123", new PurchaseBody(e164: "+5215500000000"));

// Look up a number.
var info = await client.Lookups.LookupsCompanyGetAsync("AC123", "+5215512345678");

// Verify a webhook (raw body, never a re-serialized object).
Webhook.Verify(secret, rawBody, request.Headers["X-Vinoc-Signature"]);
```

Runnable versions live in [`examples/`](examples) and are compiled by the test build.

## Authentication

Exactly one of:

* `ApiKey = new(sid, secret)`: HTTP Basic (`Authorization: Basic base64(sid:secret)`).
* `BearerToken = "..."`: `Authorization: Bearer <token>`.

With neither, the client reads `VINOC_KEY_SID` and `VINOC_KEY_SECRET` from the environment, so `new VinocClient()` works.
`VINOC_BASE_URL` overrides the base URL and `VINOC_COMPANY_ID` is exposed as `client.CompanyId` (generated methods still take
the company, `ac`, explicitly). Credentials are never printed by `ToString()` or the debug logger.

## Configuration

| Option | Default | Notes |
|---|---|---|
| `BaseUrl` | `https://omni.vinoc.mx/api/v1` | trailing slash trimmed |
| `Timeout` | 30 s | per HTTP attempt |
| `ConnectTimeout` | 10 s | handler created by the SDK only |
| `MaxRetries` | 3 | retries after the first attempt; 0 disables |
| `MaxRetryDelay` | 30 s | caps every delay, `Retry-After` included |
| `AutoIdempotencyKey` | true | add a key to every POST without one |
| `UserAgentSuffix` | none | `vinoc-omni-dotnet/1.3.0 MyApp/1.2` |
| `Logger` | none | one-line summaries, never headers or bodies |
| `InnerHandler` | none | proxy, certificates, custom stack |

Bring your own `HttpClient` (for example from `IHttpClientFactory`); it is never disposed by the SDK and its own `Timeout` still applies:

```csharp
var client = new VinocClient(new VinocClientOptions { ApiKey = new(sid, secret) }, factory.CreateClient("vinoc"));
```

## Every operation, no extra code

`client.Api<T>()` returns any generated API class (`MessagesApi`, `NumbersApi`, `WhatsAppApi`, ...) wired to the same
transport, so a regenerated spec needs no hand edits. Properties exist for the main tags: `Messages`, `Numbers`, `Lookups`,
`Verify`, `Webhooks`, `Billing`, `Campaigns`, `Contacts`, `OptOuts`, `Companies`, `Conversations`. Sync and async generated methods
both go through the retry and error pipeline.

For an endpoint newer than the SDK, use the raw helper (same auth, retries, idempotency and errors; returns decoded JSON):

```csharp
var body = await client.SendAsync(HttpMethod.Get, "/companies/AC123/things", new RawRequest
{
    Query = new Dictionary<string, object?> { ["limit"] = 10 },
});
```

## Retries

Retried: HTTP 429, 500, 502, 503, 504, connection errors and timeouts. A 429 is always retried; 5xx and network errors only when the
request is safe to repeat: GET/HEAD/PUT/DELETE/OPTIONS, or any request carrying an `Idempotency-Key`. The delay is `Retry-After`
(seconds or HTTP-date, capped at `MaxRetryDelay`) or exponential backoff with full jitter: `random(0, min(MaxRetryDelay, 0.5 s * 2^attempt))`.
After the retries are used up the last answer is raised as the typed error.

## Idempotency

Every POST gets an `Idempotency-Key` (a UUID v4) unless you supply one, and the same key is sent on every attempt of one call.
Normally pass nothing. To control it, give your own as the generated method's optional `idempotencyKey` argument (`Idempotency.NewKey()` makes one) or
`RawRequest.IdempotencyKey`. Set `AutoIdempotencyKey = false` to turn it off. `VinocResponse.IdempotentReplayed` tells you when
the API answered from its cache.

## Pagination

List endpoints return `{data, next_cursor}`. The helper works for all of them, lazily:

```csharp
await foreach (var m in Pagination.PaginateAsync<MessagePage, Message>(
    (cursor, ct) => client.Messages.MessagesListAsync("AC123", 100, cursor, ct), maxItems: 1000))
{
    Console.WriteLine(m.Id);
}

foreach (var n in Pagination.Paginate<ObjectPage, object>(cursor => client.Numbers.NumbersList("AC123", cursor: cursor))) { }
```

`Pagination.PagesAsync` yields whole pages, and `client.PaginateAsync(path, query)` iterates any list endpoint as raw JSON.
It stops when `next_cursor` is empty and never loops on a repeated cursor.

## Errors

Every failure derives from `VinocException`:

| Class | When |
|---|---|
| `VinocApiException` | any HTTP error answer: `Status`, `Code`, `Message`, `Details`, `RequestId`, `RetryAfter`, `Headers` |
| `VinocIdempotencyException` | `idempotency_key_required`, `invalid_idempotency_key`, `idempotency_key_reuse`, `idempotency_in_progress` |
| `VinocInsufficientBalanceException` | `insufficient_balance` (`TopUp`) |
| `VinocValidationException` | 422 `validation_error` (`Fields`) |
| `VinocBadRequestException` / `VinocAuthenticationException` / `VinocPermissionException` / `VinocNotFoundException` / `VinocConflictException` / `VinocRateLimitException` / `VinocServerException` | 400 / 401 / 403 / 404 / 409 / 429 / 5xx |
| `VinocConnectionException`, `VinocTimeoutException` | the request did not complete |
| `VinocWebhookSignatureException` | bad webhook signature (`Reason`: Malformed, Expired, Mismatch) |

```csharp
try { await client.Messages.MessagesSendAsync(ac, body); }
catch (VinocInsufficientBalanceException e) { Console.WriteLine(e.TopUp); }
catch (VinocValidationException e) { Console.WriteLine(e.Fields); }
catch (VinocApiException e) { Console.WriteLine($"{e.Status} {e.Code} {e.RequestId}"); }
```

## New in 1.1: Clave, short links, flows, calls, masking

Every resource of the public spec is a generated API on the client; 1.1 adds these tags:

| Resource | Accessor |
|---|---|
| Omni Clave (verification, OTP) | `Clave` (`Verify` is a kept alias) |
| Short links | `ShortLinks` |
| Omni Velo (number masking) | `Masking` |
| Flows (Cauce) | `Flows` |
| Calls | `Calls` |
| OAuth (client registration, token, revoke) | `Api<OAuthApi>()` |

Every generated class is also reachable by name through `client.api(...)`. Lists take `limit`
from 1 to 200 (default 50; a larger value is clamped). Zero, negative or non-numeric values answer `400 invalid_limit`, raised as the usual
bad-request error with `code == "invalid_limit"`. Continue with `next_cursor` (the pagination helpers do it for you). Runnable files:
the `clave`, `short-link` and `events` examples in `examples/`.

```csharp
var v = await client.Clave.VerificationsCreateAsync(ac, new VerificationCreate(to: "+5215512345678", codeLength: 6));
var r = await client.Clave.VerificationCheckAsync(ac, v.Id, new VerificationCheckBody(code: "123456")); // r.Valid
var link = await client.ShortLinks.ShortLinksCreateAsync(ac, new CreateShortLinkBody(url: "https://example.com/offer")); // link.ShortUrl
```

## Webhooks

```csharp
// ASP.NET Core minimal API
app.MapPost("/hooks/vinoc", async (HttpRequest req) =>
{
    using var ms = new MemoryStream();
    await req.Body.CopyToAsync(ms);
    try
    {
        var evt = Webhook.ConstructEvent(secret, ms.ToArray(), req.Headers["X-Vinoc-Signature"]);
        return Results.Ok();
    }
    catch (VinocWebhookSignatureException) { return Results.BadRequest(); }
});
```

`Verify` throws, `IsValid` returns a bool, `Sign` builds a header for tests and local simulators. The default tolerance is 300 s.
Comparison is constant-time (`CryptographicOperations.FixedTimeEquals`) and several `v1` signatures are accepted (secret rotation).

## OTP long poll

```csharp
var code = await client.NumbersWait.WaitForCodeAsync("AC123", "+5215500000000",
    new WaitCodeOptions { Timeout = TimeSpan.FromSeconds(90) }, cancellationToken);

var message = await client.NumbersWait.WaitForMessageAsync("AC123", "+5215500000000",
    new WaitOptions { MatchPattern = new Regex("Vinoc") }, cancellationToken);
```

Each request asks the server to hold for up to 25 s and the helper loops until the overall `Timeout` (default 120 s), then throws
`VinocTimeoutException`. Messages that do not match are skipped without being seen twice.

## Regeneration

`src/Vinoc.Omni/Generated/` is produced by `make sdk-dotnet`; do not edit it. Everything else is hand-written.

## License

MIT
