# Vinoc Omni Python SDK

Official Python client for the [Vinoc Omni](https://omni.vinoc.mx) API: SMS, numbers, lookups, verification, webhooks.
Python 3.9+, typed (pydantic v2 models), urllib3 transport.

## Install

```sh
pip install vinoc-omni
```

## Quickstart

```python
from vinoc_omni import VinocClient, SendMessageBody

client = VinocClient(api_key=("SK...", "your-secret"))   # or set VINOC_KEY_SID / VINOC_KEY_SECRET
ac = "AC..."                                              # your company id

# Send an SMS (an Idempotency-Key is added for you)
client.messages.messages_send(ac=ac, send_message_body=SendMessageBody(to="+5215522222222", body="Hola"))

# Buy a number: search, then purchase
from vinoc_omni import PurchaseBody
available = client.numbers.numbers_available(ac=ac, country="MX")
client.numbers.numbers_purchase(ac=ac, purchase_body=PurchaseBody(e164=available.data[0].e164))

# Lookup
info = client.lookups.lookups_get(number="+5215522222222")

# Verify a webhook (pass the RAW body)
from vinoc_omni import Webhook
event = Webhook.construct_event(secret, raw_body, request.headers["X-Vinoc-Signature"])
```

Every operation of the API is available as `client.<tag>.<operation>(...)`, for example `client.messages.messages_send`,
`client.numbers.numbers_list`, `client.webhooks.*`. `client.tags` lists the tags; `client.api("MessagesApi")` returns an API
object by class name. Models (`SendMessageBody`, ...) and API classes are importable from `vinoc_omni`.

## Authentication

```python
VinocClient(api_key=("SK...", "secret"))            # HTTP Basic
VinocClient(api_key={"sid": "SK...", "secret": "secret"})
VinocClient(bearer_token="...")                      # Authorization: Bearer
VinocClient()                                        # VINOC_KEY_SID + VINOC_KEY_SECRET
```

Pass exactly one of `api_key` / `bearer_token`. `VINOC_COMPANY_ID` is exposed as `client.company_id`; generated methods
still take the company (`ac`) explicitly.

## Configuration

| option | default |
|---|---|
| `base_url` (or `VINOC_BASE_URL`) | `https://omni.vinoc.mx/api/v1` |
| `timeout` | 30 s |
| `connect_timeout` | 10 s |
| `max_retries` | 3 (0 disables) |
| `max_retry_delay` | 30 s |
| `auto_idempotency_key` | `True` |
| `user_agent_suffix` | none (`vinoc-omni-python/1.4.0 MyApp/1.2`) |
| `logger` | none: a `logging.Logger` or a callable receiving a dict; Authorization and bodies are never logged |
| `verify_ssl`, `proxy` | `True`, none |

`repr(client)` never prints credentials. Use `with VinocClient(...) as client:` or `client.close()`.

## Retries

429, 500, 502, 503, 504, connection errors and timeouts are retried up to `max_retries` times, honouring `Retry-After`
(seconds or HTTP date, capped by `max_retry_delay`), else exponential backoff with full jitter. 429 is always retried; 5xx and
network errors only when the request is safe to repeat (GET/HEAD/PUT/DELETE/OPTIONS, or any request with an
`Idempotency-Key`). After the last attempt the typed error is raised.

## Idempotency

Every POST carries an `Idempotency-Key` (UUID v4), the same on every retry of one call. Pass your own with
`idempotency_key="..."` on generated methods that declare it (or the `Idempotency-Key` header through `raw`). A replayed answer
has `Idempotent-Replayed: true` (`client.raw_response(...).idempotent_replayed`, or the generated `*_with_http_info` variants).

## Pagination

```python
from vinoc_omni import paginate, paginate_pages

for number in paginate(client.numbers.numbers_list, ac=ac, limit=100, max_items=500):
    ...
for page in paginate_pages(client.numbers.numbers_list, ac=ac):
    ...
```

Works for every list endpoint (`{data, next_cursor}`), lazily, and never loops on a repeated cursor.

## Errors

`VinocError` > `ApiError` (`status`, `code`, `message`, `details`, `request_id`, `retry_after`, `headers`) with
`IdempotencyError`, `InsufficientBalanceError` (`.top_up`), `ValidationError` (`.fields`), `BadRequestError`,
`AuthenticationError`, `PermissionError`, `NotFoundError`, `ConflictError`, `RateLimitError`, `ServerError`.
Also `VinocConnectionError`, `VinocTimeoutError`, `WebhookSignatureError` (`.reason`: `malformed|expired|mismatch`).
(`vinoc_omni.PermissionError` shadows the builtin only if you star-import it.)

## OTP long poll

```python
code = client.wait_for_code(ac, "+5215511111111", timeout=120)          # or client.numbers.wait_for_code(...)
msg = client.wait_for_message(ac, pn, match=r"verification", timeout=60)
```

Raises `VinocTimeoutError` when nothing (matching) arrives in time.

## New in 1.1: Clave, short links, flows, calls, masking

Every resource of the public spec is a generated API on the client; 1.1 adds these tags:

| Resource | Accessor |
|---|---|
| Omni Clave (verification, OTP) | `clave` (`verify` is a kept alias) |
| Short links | `short_links` |
| Omni Velo (number masking) | `masking` |
| Flows (Cauce) | `flows` |
| Calls | `calls` |
| OAuth (client registration, token, revoke) | `oauth` |

Every generated class is also reachable by name through `client.api(...)`. Lists take `limit`
from 1 to 200 (default 50; a larger value is clamped). Zero, negative or non-numeric values answer `400 invalid_limit`, raised as the usual
bad-request error with `code == "invalid_limit"`. Continue with `next_cursor` (the pagination helpers do it for you). Runnable files:
the `clave`, `short-link` and `events` examples in `examples/`.

```python
v = client.clave.verifications_create(ac=ac, verification_create=VerificationCreate(to="+5215512345678", code_length=6))
r = client.clave.verification_check(ac=ac, id=v.id, verification_check_body=VerificationCheckBody(code="123456"))  # r.valid
link = client.short_links.short_links_create(ac=ac, create_short_link_body=CreateShortLinkBody(url="https://example.com/offer"))  # link.short_url
```

## Webhooks

`Webhook.verify(secret, raw_body, header, tolerance=300)` raises `WebhookSignatureError`; `Webhook.is_valid(...)` returns a bool;
`Webhook.sign(secret, body, t)` helps tests; `Webhook.construct_event(...)` verifies then parses JSON.

## Escape hatch

`client.raw("GET", "/companies/AC.../something", query={...})` goes through the same auth, retries and errors and returns JSON.

## Regeneration

`vinoc_omni/generated` is generated by `make sdk-python`; do not edit it. Everything else is hand-written.

## License

MIT
