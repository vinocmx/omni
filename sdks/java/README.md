# Vinoc Omni SDK for Java

Official Java client for the [Vinoc Omni](https://omni.vinoc.mx) API: SMS, numbers, lookups, verification and webhooks.
Java 11+, built on OkHttp and Gson. The typed client in `mx.vinoc.omni.generated` is produced from the OpenAPI spec; the
hand-written layer (`mx.vinoc.omni`) adds authentication, retries, idempotency, typed errors, pagination, webhook verification
and the OTP long-poll.

Spanish: [README.es-MX.md](README.es-MX.md)

## Install

Maven:

```xml
<dependency>
  <groupId>mx.vinoc</groupId>
  <artifactId>omni</artifactId>
  <version>1.3.0</version>
</dependency>
```

Gradle:

```groovy
implementation 'mx.vinoc:omni:1.3.0'
```

## Quickstart

```java
import mx.vinoc.omni.*;
import mx.vinoc.omni.generated.model.*;

try (VinocClient client = VinocClient.builder().apiKey("SK...", "secret").build()) {
  String ac = "AC...";                                    // your company id

  // Send an SMS (the SDK adds an Idempotency-Key and keeps it across retries; pass your own as last argument to control it)
  client.messages().messagesSend(ac,
      new SendMessageBody().to("+5215512345678").body("Hola"), null);

  // Buy a number
  AvailableNumbers found = client.numbers().numbersAvailable(ac, "MX", null, null, null, "5", null);
  client.numbers().numbersPurchase(ac, new PurchaseBody(/* the number you picked */), null);

  // Lookup
  LookupResponse info = client.lookups().lookupsCompanyGet(ac, "+5215512345678", null, null);
}
```

Verify a webhook (always with the RAW body, never a re-serialized object):

```java
JsonObject event = Webhook.constructEvent(secret, rawBody, request.getHeader("X-Vinoc-Signature"));
```

More in [`examples/`](examples): `SendSms`, `BuyNumber`, `Lookup`, `VerifyWebhook`, `OtpWait`, `Paginate` (all compiled by the build).

## Authentication and configuration

```java
VinocClient.builder()
    .apiKey("SK...", "secret")          // HTTP Basic; or .bearerToken("...") (exactly one)
    .baseUrl("https://omni.vinoc.mx/api/v1")   // default
    .timeout(Duration.ofSeconds(30))    // per attempt (read/write); connectTimeout default 10 s
    .maxRetries(3)                      // 0 disables
    .maxRetryDelay(Duration.ofSeconds(30))
    .autoIdempotencyKey(true)
    .userAgentSuffix("MyApp/1.2")       // vinoc-omni-java/1.3.0 MyApp/1.2
    .logger(System.out::println)        // method, path, status only: never credentials or bodies
    .httpClient(myOkHttpClient)         // proxy / TLS: the SDK derives from it
    .build();
```

Without credentials the builder reads `VINOC_KEY_SID` and `VINOC_KEY_SECRET`; `VINOC_BASE_URL` overrides the base URL and
`VINOC_COMPANY_ID` is exposed as `client.companyId()` (generated methods still take the company id explicitly).
`toString()` of the client and the builder never prints credentials.

Every generated API class is available with no hand-written code: `client.api(CampaignsApi.class)`, or `client.api("Campaigns")`.
`client.apiClient()` returns the configured generated `ApiClient`.

## Retries

Retried: HTTP 429, 500, 502, 503, 504 and network errors/timeouts. 429 is always retried; 5xx and network errors only for
GET/HEAD/PUT/DELETE/OPTIONS or a request carrying an `Idempotency-Key`. The delay is `Retry-After` (seconds or HTTP date,
capped by `maxRetryDelay`), otherwise exponential backoff with full jitter: `random(0, min(maxRetryDelay, 0.5 s * 2^attempt))`.
This happens inside an OkHttp interceptor, so every generated call benefits.

## Idempotency

Every POST gets an `Idempotency-Key` (UUID v4) automatically, also through generated methods: pass `null` for their optional
`idempotencyKey` argument. The same key is sent on every retry of one call. To control it yourself pass your own (8-128 chars of
`[A-Za-z0-9-_.:]`, e.g. `Idempotency.newKey()` stored with your order); it wins over the automatic one. `Idempotent-Replayed: true`
is visible through `client.raw().send(...).idempotentReplayed()` or the generated `*WithHttpInfo` variants.

## Pagination

```java
Paginator<Object> all = Paginator.paginate(cursor -> client.numbers().numbersList(ac, null, null, null, null, 100, cursor), Object.class);
for (Object n : all) { ... }                       // lazy, one page at a time
all.stream().limit(10).forEach(System.out::println);
for (List<Object> page : all.pages()) { ... }       // page level
all.maxItems(500).toList();
```

Works for every `{data, next_cursor}` list endpoint (generated page models, `JsonObject`, `Map`). It stops on a null/empty or
repeated cursor. `client.raw().paginate("/path", query)` does the same over raw JSON.

## Errors

All failures are unchecked `mx.vinoc.omni.errors.VinocException`s, thrown straight from generated calls:

| Class | When |
|---|---|
| `VinocApiException` | any HTTP error answer (`status()`, `code()`, `getMessage()`, `details()`, `requestId()`, `retryAfter()`, `headers()`) |
| `IdempotencyException` | `idempotency_key_required`, `invalid_idempotency_key`, `idempotency_key_reuse`, `idempotency_in_progress` |
| `InsufficientBalanceException` | `insufficient_balance` (`topUp()`) |
| `ValidationException` | 422 `validation_error` (`fields()`) |
| `BadRequestException`, `AuthenticationException`, `PermissionDeniedException`, `NotFoundException`, `ConflictException`, `RateLimitException`, `ServerException` | 400, 401, 403, 404, 409, 429, 5xx |
| `VinocConnectionException`, `VinocTimeoutException` | network failure, timeout |
| `WebhookSignatureException` | bad signature (`reason()`: MALFORMED, EXPIRED, MISMATCH) |

```java
try { ... } catch (InsufficientBalanceException e) { System.out.println(e.topUp()); }
catch (VinocApiException e) { System.err.println(e.status() + " " + e.code() + " " + e.requestId()); }
```

## New in 1.1: Clave, short links, flows, calls, masking

Every resource of the public spec is a generated API on the client; 1.1 adds these tags:

| Resource | Accessor |
|---|---|
| Omni Clave (verification, OTP) | `clave()` (`verify` is a kept alias) |
| Short links | `shortLinks()` |
| Omni Velo (number masking) | `masking()` |
| Flows (Cauce) | `flows()` |
| Calls | `calls()` |
| OAuth (client registration, token, revoke) | `api(OAuthApi.class)` |

Every generated class is also reachable by name through `client.api(...)`. Lists take `limit`
from 1 to 200 (default 50; a larger value is clamped). Zero, negative or non-numeric values answer `400 invalid_limit`, raised as the usual
bad-request error with `code == "invalid_limit"`. Continue with `next_cursor` (the pagination helpers do it for you). Runnable files:
the `clave`, `short-link` and `events` examples in `examples/`.

```java
VerificationObject v = client.clave().verificationsCreate(ac, new VerificationCreate().to("+5215512345678").codeLength(6), null);
VerificationCheckResult r = client.clave().verificationCheck(ac, v.getId(), new VerificationCheckBody().code("123456")); // r.getValid()
ShortLink link = client.shortLinks().shortLinksCreate(ac, new CreateShortLinkBody().url("https://example.com/offer")); // link.getShortUrl()
```

## OTP long-poll

```java
String code = client.numbersWait().waitForCode(ac, "PN...", NumbersWait.Options.create().timeout(Duration.ofSeconds(120)));
JsonObject sms = client.numbersWait().waitForMessage(ac, "PN...", NumbersWait.Options.create().matchRegex("(?i)code"));
```

It repeats `GET /companies/{ac}/numbers/{pn}/messages:wait` (up to 25 s per request) until the overall timeout, then throws
`VinocTimeoutException`. Messages rejected by the filter are skipped without being seen twice.

## Raw requests

`client.raw().request("GET", "/some/new/endpoint", RawRequest.create().query("limit", 5))` goes through the same transport (auth,
retries, idempotency, errors) and returns decoded JSON.

## Regeneration

The package `mx.vinoc.omni.generated` is produced by `make sdk-java`; do not edit it. Everything else is hand-written and needs
no change when the spec changes.

## Development

`sh sdks/scripts/sdks.sh test java` (Docker only) runs the unit tests against an in-process HTTP server and compiles the examples.

License: MIT.
