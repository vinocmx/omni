# Vinoc Omni PHP SDK

Official PHP client for the [Vinoc Omni](https://omni.vinoc.mx) API: SMS, numbers, lookups and webhooks.
PHP 8.1+, built on Guzzle 7. `src/Generated` is produced from the OpenAPI spec; the hand-written layer adds
authentication, retries, idempotency, typed errors, pagination, webhook verification and an OTP long poll.

## Install

```sh
composer require vinoc/omni
```

The package version is the tag (kept equal to `sdks/VERSION`, MAJOR.MINOR = API spec version).

## Quickstart

```php
use Vinoc\Omni\VinocClient;
use Vinoc\Omni\Generated\Model\SendMessageBody;
use Vinoc\Omni\Generated\Model\PurchaseBody;
use Vinoc\Omni\Webhook;

$client = new VinocClient([
    'apiKey' => ['sid' => 'SK...', 'secret' => '...'],   // or set VINOC_KEY_SID / VINOC_KEY_SECRET
]);
$ac = 'AC...'; // company id (also $client->companyId from VINOC_COMPANY_ID)

// Send an SMS (an Idempotency-Key is added automatically)
$client->messages->messagesSend($ac, new SendMessageBody([
    'from' => '+5215511111111', 'to' => '+5215522222222', 'body' => 'Hola',
]));

// Buy a number
$free = $client->numbers->numbersAvailable($ac, 'MX')->getData()[0];
$client->numbers->numbersPurchase($ac, new PurchaseBody(['e164' => $free->getE164()]));

// Lookup
$info = $client->lookups->lookupsCompanyGet($ac, '+5215522222222');

// Verify a webhook (RAW body, never the parsed one)
$event = Webhook::constructEvent($secret, file_get_contents('php://input'), $_SERVER['HTTP_X_VINOC_SIGNATURE'] ?? '');
```

More in [`examples/`](examples).

## Every operation, no extra code

Each spec tag has a generated class (`MessagesApi`, `NumbersApi`, `SenderPoolsApi`, ...). Reach them as properties
(`$client->messages`, `$client->senderPools`), by tag name or by class: `$client->api('numbers')`,
`$client->api(NumbersApi::class)`. They are discovered from `src/Generated/Api`, so a regenerated spec needs no manual work.
All of them share one Guzzle client, so auth, retries, idempotency and error mapping apply to every call.

## Authentication and configuration

Pass exactly one of `apiKey` (`['sid' => ..., 'secret' => ...]`, HTTP Basic) or `bearerToken`. With neither, the client reads
`VINOC_KEY_SID` + `VINOC_KEY_SECRET`.

| option | default | notes |
|---|---|---|
| `baseUrl` | `https://omni.vinoc.mx/api/v1` | env `VINOC_BASE_URL`; trailing slash trimmed |
| `timeout` | 30 | seconds, whole request |
| `connectTimeout` | 10 | seconds |
| `maxRetries` | 3 | `0` disables retries |
| `maxRetryDelay` | 30 | seconds, cap for any wait |
| `autoIdempotencyKey` | true | add an `Idempotency-Key` to every POST |
| `appName` / `userAgentSuffix` | none | `vinoc-omni-php/1.3.0 MyApp/1.2` |
| `logger` | none | `callable(string $message, array $context)` or an object with `debug()` (PSR-3); `Authorization` and bodies are never logged |
| `sleeper`, `jitter`, `handler` | | injectable sleep / jitter / Guzzle base handler (tests) |

`(string) $client`, `print_r` and `var_dump` print `***` for credentials; the client cannot be serialized.

## Retries

429, 500, 502, 503 and 504 and connection errors/timeouts are retried. A 429 is always retried; 5xx and network errors only
when the request is safe to repeat (GET/HEAD/PUT/DELETE/OPTIONS, or any request with an `Idempotency-Key`). The wait is the
`Retry-After` header (seconds or HTTP date, capped at `maxRetryDelay`), else exponential backoff with full jitter:
`random(0, min(maxRetryDelay, 0.5 * 2^attempt))`. Retries are synchronous, also for the `*Async` generated variants.

## Idempotency

Every POST gets a UUID v4 `Idempotency-Key` unless you set one; the same key is used on every attempt of one call. To use your
own, pass it as the optional `$idempotency_key` argument of the generated operation (or `idempotencyKey` in `raw()`); it always wins.
`$client->rawResponse(...)` exposes response headers such as `idempotent-replayed`; the generated `*WithHttpInfo` methods return them too.

## Pagination

```php
use Vinoc\Omni\Pagination\Paginator;

foreach (Paginator::paginate(fn (?string $cursor) => $client->messages->messagesList($ac, 100, $cursor)) as $message) {
    echo $message->getId(), "\n";
}
// Paginator::pages($call) yields whole pages; options: cursor, maxItems, maxPages. `$client->paginate(...)` is the same.
```

It is lazy, stops when `next_cursor` is empty and never loops on a repeated cursor.

## Errors

All failures extend `Vinoc\Omni\Errors\VinocError`. HTTP answers are `ApiError` with `status`, `errorCode` (the API `code`; `code`
is taken by `Exception`), `getMessage()`, `details`, `requestId`, `retryAfter`, `headers`.

| canonical name | class | when |
|---|---|---|
| `VinocError` | `VinocError` | any SDK failure |
| `ApiError` | `ApiError` | other HTTP answers |
| `IdempotencyError` | `IdempotencyError` | `idempotency_*` codes |
| `InsufficientBalanceError` | `InsufficientBalanceError` | `insufficient_balance` (`topUp()`) |
| `ValidationError` | `ValidationError` | 422 `validation_error` (`fields()`) |
| `BadRequestError` | `BadRequestError` | other 400 |
| `AuthenticationError` | `AuthenticationError` | 401 |
| `PermissionError` | `PermissionError` | 403 |
| `NotFoundError` | `NotFoundError` | 404 |
| `ConflictError` | `ConflictError` | other 409 |
| `RateLimitError` | `RateLimitError` | 429 |
| `ServerError` | `ServerError` | >= 500 |
| `ConnectionError` | `VinocConnectionError` | network failure |
| `TimeoutError` | `VinocTimeoutError` | request or wait timed out |
| `WebhookSignatureError` | `WebhookSignatureError` | bad signature (`reason`: malformed, expired, mismatch) |

Errors raised by generated calls are these typed errors, never the generated `ApiException`.

## OTP long poll

```php
$code = $client->waitForCode($ac, 'PN...', ['timeout' => 120]);           // first otp candidate or \d{4,8} in the body
$msg  = $client->waitForMessage($ac, 'PN...', ['match' => '/Vinoc/', 'since' => 'MO...']);
```

Each request asks for `min(pollTimeout=25, remaining)` seconds; a non-matching message moves `since` to its id. When the overall
`timeout` (default 120 s) passes, `VinocTimeoutError` is raised. Also available as `Vinoc\Omni\NumbersWait`.

## New in 1.1: Clave, short links, flows, calls, masking

Every resource of the public spec is a generated API on the client; 1.1 adds these tags:

| Resource | Accessor |
|---|---|
| Omni Clave (verification, OTP) | `clave` (`verify` is a kept alias) |
| Short links | `shortLinks` |
| Omni Velo (number masking) | `masking` |
| Flows (Cauce) | `flows` |
| Calls | `calls` |
| OAuth (client registration, token, revoke) | `oauth` |

Every generated class is also reachable by name through `client.api(...)`. Lists take `limit`
from 1 to 200 (default 50; a larger value is clamped). Zero, negative or non-numeric values answer `400 invalid_limit`, raised as the usual
bad-request error with `code == "invalid_limit"`. Continue with `next_cursor` (the pagination helpers do it for you). Runnable files:
the `clave`, `short-link` and `events` examples in `examples/`.

```php
$v = $client->clave->verificationsCreate($ac, new VerificationCreate(['to' => '+5215512345678', 'code_length' => 6]));
$r = $client->clave->verificationCheck($ac, $v->getId(), new VerificationCheckBody(['code' => '123456'])); // $r->getValid()
$link = $client->shortLinks->shortLinksCreate($ac, new CreateShortLinkBody(['url' => 'https://example.com/offer'])); // $link->getShortUrl()
```

## Webhooks

`Webhook::verify` (throws), `isValid` (bool), `constructEvent` (verify + decode) and `sign` (tests). Header
`X-Vinoc-Signature: t=<unix>,v1=<hex>`; HMAC-SHA256 over `"<t>.<raw body>"`; tolerance 300 s (`['tolerance' => 300]`).

## Escape hatch

`$client->raw('GET', '/companies/AC.../something', ['query' => [...], 'body' => [...], 'headers' => [...]])` goes through the same
transport and returns decoded JSON.

## Regeneration

`src/Generated` is generated by `make sdk-php`; do not edit. Tests: `sh sdks/scripts/sdks.sh test php` (Docker only).

License: MIT.
