# @vinoc/omni

Official Node.js / TypeScript SDK for the [Vinoc Omni](https://omni.vinoc.mx) API: SMS, numbers, lookups, verification and webhooks.
Zero runtime dependencies (global `fetch` and `node:crypto`), ESM, full types. Requires Node 18+.

Español (México): [README.es-MX.md](./README.es-MX.md)

## Install

```sh
npm install @vinoc/omni
```

## Quickstart

```ts
import { VinocClient, paginate, Webhook } from '@vinoc/omni';

const client = new VinocClient({ apiKey: { sid: process.env.VINOC_KEY_SID!, secret: process.env.VINOC_KEY_SECRET! } });
const ac = 'AC123'; // your company id (also available as client.companyId from VINOC_COMPANY_ID)

// Send an SMS
await client.messages.messagesSend({
  ac,
  sendMessageBody: { to: '+5215512345678', body: 'Hola desde Vinoc Omni' },
});

// Buy a number
await client.numbers.numbersPurchase({
  ac,
  purchaseBody: { e164: '+5215500000000' },
});

// Look a number up
const info = await client.lookups.lookupsCompanyGet({ ac, number: '+5215512345678' });

// Verify a webhook (pass the RAW body, never a parsed object)
const event = Webhook.constructEvent(process.env.WEBHOOK_SECRET!, rawBody, req.headers['x-vinoc-signature'] as string);
```

Runnable versions live in [`examples/`](./examples).

## Authentication

```ts
new VinocClient({ apiKey: { sid: 'SK...', secret: '...' } }); // HTTP Basic
new VinocClient({ bearerToken: '...' });                       // Authorization: Bearer
new VinocClient();                                              // VINOC_KEY_SID + VINOC_KEY_SECRET
```

Pass exactly one of `apiKey` / `bearerToken`. `VINOC_BASE_URL` overrides the base URL and `VINOC_COMPANY_ID` is exposed as `client.companyId`.
Credentials are never printed: `String(client)`, `util.inspect` and the logger show `***`.

## Configuration

| option | default | |
|---|---|---|
| `baseUrl` | `https://omni.vinoc.mx/api/v1` | trailing slash trimmed |
| `timeout` | `30000` | ms, whole request |
| `maxRetries` | `3` | `0` disables retries |
| `maxRetryDelay` | `30000` | ms cap on any delay |
| `autoIdempotencyKey` | `true` | key on every POST that has none |
| `userAgentSuffix` | | `vinoc-omni-node/1.4.0 MyApp/1.2` |
| `logger` | | `(event) => void`; no secrets, no bodies |
| `fetch` | global `fetch` | custom implementation |

Every generated API class is reachable with no hand-written glue: `client.messages`, `client.numbers`, `client.lookups`, `client.billing`,
`client.verify`, `client.webhooks`... and, for any class (including ones added by a future regeneration), `client.api(SomeApi)`.
`client.raw(method, path, { query, body, headers })` sends any request through the same transport and returns decoded JSON.

## Retries

HTTP 429, 500, 502, 503, 504 and connection errors/timeouts are retried inside the transport, so every generated call gets it.
429 is always retried; 5xx and network errors only for GET/HEAD/PUT/DELETE/OPTIONS or a request that carries an `Idempotency-Key`.
The delay is `Retry-After` (capped) or exponential backoff with full jitter (`random(0, min(maxRetryDelay, 0.5s * 2^attempt))`).
When retries run out, the last answer becomes a typed error.

## Idempotency

Every POST gets an `Idempotency-Key` automatically (the same one on every attempt of a call), so you normally pass nothing.
To retry the same intent across calls or processes, pass your own with `idempotencyKey: newIdempotencyKey()` (store it): an explicit key always wins.

## Pagination

```ts
for await (const n of paginate((cursor) => client.numbers.numbersList({ ac, limit: 100, cursor }), { maxItems: 500 })) { ... }
```

`paginatePages` yields whole pages. Works for any `{data, next_cursor}` endpoint; stops on an empty or repeated cursor.

## Errors

`VinocError` > `ApiError` (`status`, `code`, `message`, `details`, `requestId`, `retryAfter`, `headers`) with subclasses
`IdempotencyError`, `InsufficientBalanceError` (`topUp`), `ValidationError` (`fields`), `BadRequestError`, `AuthenticationError`,
`PermissionError`, `NotFoundError`, `ConflictError`, `RateLimitError`, `ServerError`. Network failures raise `VinocConnectionError`,
timeouts `VinocTimeoutError`, bad webhook signatures `WebhookSignatureError` (`reason`: `malformed | expired | mismatch`).

## OTP long poll

```ts
const code = await client.waitForCode(ac, '+5215500000000', { timeout: 90_000 });
const msg = await client.waitForMessage(ac, pn, { match: /Vinoc/, since: lastMoId });
```

Built on `client.raw` (`GET /companies/{ac}/numbers/{pn}/messages:wait`), 25 s per poll, 120 s overall by default. On expiry it throws
`VinocTimeoutError`. Also exported as plain functions `waitForMessage(client, ...)`, `waitForCode(client, ...)`.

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

```ts
const v = await client.clave.verificationsCreate({ ac, verificationCreate: { to: '+5215512345678', codeLength: 6 } });
const r = await client.clave.verificationCheck({ ac, id: v.id, verificationCheckBody: { code: '123456' } }); // r.valid
const link = await client.shortLinks.shortLinksCreate({ ac, createShortLinkBody: { url: 'https://example.com/offer' } }); // link.shortUrl
```

## Webhooks

`Webhook.verify(secret, rawBody, header, { tolerance = 300, now })` throws `WebhookSignatureError`; `Webhook.isValid` returns a boolean;
`Webhook.sign(secret, body, t)` helps tests; `Webhook.constructEvent` verifies then parses JSON.

## Regeneration

`src/generated` is generated by `make sdk-node` from `openapi/omni-public.json`; do not edit it. Everything else is hand-written.

## License

MIT
