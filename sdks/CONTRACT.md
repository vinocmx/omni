# Hand-written layer contract (all seven SDKs)

The generated code (`<lang>/.../generated`, never edited by hand) is a typed client for every operation in
`openapi/omni-public.json`. The hand-written layer is the same small set of behaviours in every language, spelled the way that
language's developers expect. This file is the contract; `conformance/` holds the shared test vectors.

Names below are canonical; use the language's casing (`maxRetries` / `max_retries` / `MaxRetries`).

Rust (added in 1.4): `Client`/`ClientBuilder` (`config()` is passed to every generated call, `raw`, `company_id`), a single `Error` enum with `ApiError` and
`ErrorKind` for the classes below, `paginate` -> `Paginator`, `Webhook`, `Client::wait_for_message`/`wait_for_code`. Retries live in a `reqwest-middleware`
layer under the generated calls; timeouts and errors are `Error::Timeout`/`Error::Connection`.

## Client

* Tag accessors added in 1.1 (spelled per language): `clave` (the former `verify`, kept as an alias; generated class `OmniClaveApi`), `masking` (`OmniVeloApi`),
  `shortLinks`, `flows`, `calls`; the rest (`oauth`, ...) through `api(...)`. Languages that resolve tags dynamically (Python, PHP) alias them; Node, Java and .NET declare them.
* `VinocClient` (Go: `omni.Client`, .NET: `VinocClient`) wraps the generated API classes and exposes them as properties/methods
  grouped by spec tag (`client.messages`, `client.numbers`, ... or the generated `*Api` objects through `client.api(...)`/accessors:
  whichever is natural, but EVERY generated operation must be reachable without hand-written code per operation, so a regenerated
  spec needs no manual work).
* Options: `apiKey {sid, secret}` (HTTP Basic: `Authorization: Basic base64(sid:secret)`), OR `bearerToken` (`Authorization:
  Bearer <token>`); exactly one. Environment fallback when neither is given: `VINOC_KEY_SID` + `VINOC_KEY_SECRET`; `VINOC_BASE_URL`
  overrides the base URL; `VINOC_COMPANY_ID` is exposed as `client.companyId` (a convenience: generated methods still take the company
  path parameter `ac` explicitly).
* `baseUrl` default = the spec's `servers[0].url` (`https://omni.vinoc.mx/api/v1`), trailing slash trimmed.
* `timeout` default 30 s (whole request), `connectTimeout` where the runtime supports it (10 s).
* `maxRetries` default 3 (retries after the first attempt; 0 disables), `maxRetryDelay` default 30 s.
* `autoIdempotencyKey` default true. `userAgentSuffix`/`appName` optional (appended: `vinoc-omni-<lang>/<version> MyApp/1.2`).
* `logger`/debug hook is optional and NEVER receives secrets: Authorization, the secret, the bearer token and bodies are redacted;
  `toString`/`repr`/`__str__`/`String()` of the client and its options print `***` for credentials.
* `client.raw(method, path, {query, body, headers})` (Go `Do`, .NET `SendAsync`): a generic request through the SAME transport
  (auth, retries, idempotency, user-agent, error mapping). It returns decoded JSON. It is the escape hatch for endpoints newer than the SDK and what
  the long-poll helper uses.
* The version constant `SDK_VERSION` comes from `sdks/VERSION` (kept in the package manifest; a unit test asserts UA == `vinoc-omni-<lang>/<version>`).
* User-Agent: exactly `vinoc-omni-<lang>/<version>` with `<lang>` in `node python php java go dotnet rust`.

## Retries (inside the transport, so generated calls get them for free)

* Retry on HTTP 429, 500, 502, 503, 504 and on connection errors/timeouts.
  * 429 is always retried (the request was not processed).
  * 5xx and network errors are retried only when the request is safe to repeat: GET/HEAD/PUT/DELETE/OPTIONS, or any request carrying an
    `Idempotency-Key`. A POST/PATCH without a key is not retried on 5xx/network errors.
* Delay = `Retry-After` when present (delta-seconds or HTTP-date; cap at `maxRetryDelay`), else exponential backoff with full jitter:
  `random(0, min(maxRetryDelay, 0.5 s * 2^attempt))`. The jitter source and the sleep function are injectable so tests run instantly.
* The SAME `Idempotency-Key` is sent on every attempt of one logical call. After the retries are exhausted the last response is
  mapped to the typed error (or the last network error is raised as `ConnectionError`/`TimeoutError`).

## Idempotency

* `newIdempotencyKey()` -> UUID v4 string (8-128 chars of `[A-Za-z0-9-_.:]`, as the API requires).
* Every POST gets an `Idempotency-Key` automatically unless the caller supplied one (per-call option, or by setting the header through the
  generated call's own header parameter when the spec declares it, e.g. `lookups`). `autoIdempotencyKey=false` turns it off.
* The response header `Idempotent-Replayed: true` is reachable by callers who need it (raw/with-response variants where the runtime allows).

## Typed errors (`conformance/errors.json`)

`VinocError` (any SDK failure) -> `ApiError` (an HTTP answer) with `status`, `code`, `message`, `details`, `requestId` (header
`X-Request-Id`), `retryAfter` (seconds, from `Retry-After`), `headers`, plus subclasses chosen by `error.code` first, then status:

| class | when |
|---|---|
| `IdempotencyError` | code in `idempotency_key_required`, `invalid_idempotency_key`, `idempotency_key_reuse`, `idempotency_in_progress` |
| `InsufficientBalanceError` | code `insufficient_balance` (`topUp` = `details.top_up`) |
| `ValidationError` | 422 `validation_error` (`fields` = `details.fields`) |
| `BadRequestError` | other 400, including `invalid_limit` (a list `limit` that is 0, negative or not a number; `code` carries it) |
| `AuthenticationError` | 401 |
| `PermissionError` | 403 |
| `NotFoundError` | 404 |
| `ConflictError` | other 409 |
| `RateLimitError` | 429 |
| `ServerError` | >= 500 |
| `ApiError` | anything else |

Also `ConnectionError` (network), `TimeoutError` (request timed out) and `WebhookSignatureError` (all extend `VinocError`; name them
`VinocConnectionError`/`VinocTimeoutError` where the language already has a builtin of that name). A response that is not the envelope maps by status with code `http_<status>` and a truncated
(<= 200 chars) body as the message. Error `toString` never includes request headers.

## Pagination (`{data, next_cursor}` + `?limit=&cursor=`)

`limit` is an integer from 1 to 200 (default 50; the API clamps a larger value and answers `400 invalid_limit` for 0, negative or non-numeric values, which maps to `BadRequestError` with that `code`; see `conformance/errors.json`). Generated list calls take it as a number.

A generic helper that works for EVERY list endpoint now and in future: `paginate(call, params)`, where `call(cursor)` performs one page request
and the page exposes `data` and `next_cursor`. Yields items lazily (async iterator / generator / `Iterable` / `iter.Seq`/ `IAsyncEnumerable`),
stops when `next_cursor` is null/empty, never loops on a repeated cursor, and has `pages(...)` for page-level iteration and an optional
`maxItems`.

## Webhook verification (`conformance/webhook-vectors.json`)

Same algorithm as `crates/auth/src/webhook.rs` and `apps/docs/src/content/docs/concepts/webhooks.mdx`: header
`X-Vinoc-Signature: t=<unix>,v1=<hex>[,v1=<hex>...]`; MAC = HMAC-SHA256(secret, `"<t>.<raw body bytes>"`); accept when ANY `v1` matches,
constant-time compare; reject when `|now - t| > tolerance` (default 300 s). API: `Webhook.verify(secret, rawBody, header, {tolerance, now})`
(throws `WebhookSignatureError` with `reason` in `malformed|expired|mismatch`), `Webhook.isValid(...)` (bool), `Webhook.sign(secret, body, t)` (for tests
and local simulators), `Webhook.constructEvent(...)` (verify, then parse JSON). Takes the RAW body (string or bytes), never a parsed object.

## Long poll (`numbers/{pn}/messages:wait`, OTP flow)

`numbers.waitForMessage(ac, pn, {since, timeout, pollTimeout, match, signal})` (hand-written over `client.raw`, so it works before and after the
endpoint appears in the generated code): `GET /companies/{ac}/numbers/{pn}/messages:wait?since=<MO id|RFC3339>&timeout=<1..30>` returns
`{"timed_out": bool, "data": InboundMessage|null}`. The helper loops: each call asks for `min(pollTimeout=25, remaining)` seconds; on `timed_out` it continues
until the overall `timeout` (default 120 s) elapses, then raises `VinocTimeoutError`/returns null (language choice, documented); when a message arrives and `match` (predicate or regex on `body`) is
given and does not match, it continues from that message's id (`since=<id>`) so nothing is skipped or seen twice. Returns the message (decoded JSON object/dict/map).
`waitForCode(ac, pn, {since, timeout, pattern=\d{4,8}})` convenience returns the first `otp_candidates` entry or the first regex match in `body`.
The per-request HTTP timeout must exceed `pollTimeout` (use `pollTimeout + 10 s`).

## Packaging and layout

* Hand-written code never lives inside the generated directory; generated code never imports hand-written code.
* Version = `sdks/VERSION` (SemVer; MAJOR.MINOR equals the spec's `info.version`, PATCH is SDK-only). `CHANGELOG.md` per SDK.
* `README.md` (EN) and `README.es-MX.md` (ES-MX) with install, quickstart (send SMS, buy a number, lookup, verify a webhook),
  auth, retries, idempotency, pagination, errors, OTP wait; `examples/` with runnable files that are compiled/linted by the tests.
* `test.sh` in each SDK dir runs inside the language container (see `scripts/sdks.sh test`): it must install dependencies, run
  the unit tests against an in-process mock HTTP server (no real network, no real credentials) and exit non-zero on failure.
* Tests must cover: auth header (basic + bearer), base URL, UA, query/body round trip of at least one generated operation (send SMS, list numbers), auto
  idempotency key (present, stable across retries, user-supplied wins), retry on 429 with Retry-After, retry on 503 then success, no retry of keyless POST on 500,
  retries exhausted -> typed error, error mapping (`conformance/errors.json`), timeout, pagination across 3 pages, webhook vectors, long poll (timed_out loop, match
  filter), secret never appears in `repr`/logs.
