# Vinoc Omni Rust SDK

Official Rust SDK for the [Vinoc Omni](https://omni.vinoc.mx) API: SMS, numbers, lookups, verification, flows and webhooks.
It combines a **generated typed client** for every operation (`vinoc_omni::apis`, `vinoc_omni::models`) with a small hand-written
layer: authentication, retries, automatic idempotency keys, typed errors, pagination, webhook verification and an OTP long-poll helper.

Async (Tokio). Built and tested with the current stable Rust toolchain (1.96).

## Install

```sh
cargo add vinoc-omni tokio --features tokio/macros,tokio/rt-multi-thread
```

or in `Cargo.toml`:

```toml
[dependencies]
vinoc-omni = "1.4"
tokio = { version = "1", features = ["macros", "rt-multi-thread"] }
```

TLS is rustls by default. To use the platform's TLS library instead:
`vinoc-omni = { version = "1.4", default-features = false, features = ["native-tls"] }`.

## Quickstart

```rust
use vinoc_omni::apis::{lookups_api, messages_api, numbers_api};
use vinoc_omni::models::{PurchaseBody, SendMessageBody};
use vinoc_omni::{Client, Error, Webhook};

#[tokio::main]
async fn main() -> Result<(), Error> {
    // Credentials from VINOC_KEY_SID / VINOC_KEY_SECRET, company from VINOC_COMPANY_ID.
    let client = Client::from_env()?;
    let ac = client.company_id().expect("VINOC_COMPANY_ID").to_string();

    // Send an SMS. The SDK adds an Idempotency-Key (the same on every retry); `idempotency_key: Some(..)` overrides it.
    messages_api::messages_send(
        client.config(),
        messages_api::MessagesSendParams {
            ac: ac.clone(),
            send_message_body: SendMessageBody::new("Your code is 123456".into(), "+5215522222222".into()),
            idempotency_key: None,
        },
    )
    .await?;

    // Buy a number.
    let avail = numbers_api::numbers_available(
        client.config(),
        numbers_api::NumbersAvailableParams {
            ac: ac.clone(), country: Some("MX".into()), r#type: None, capability: None, contains: None, area: None,
            limit: Some(5), cursor: None, max_wait_ms: None,
        },
    )
    .await?;
    let bought = numbers_api::numbers_purchase(
        client.config(),
        numbers_api::NumbersPurchaseParams { ac, purchase_body: PurchaseBody::new(avail.data[0].e164.clone()), idempotency_key: None },
    )
    .await?;
    println!("{bought}");

    // Look a number up.
    let found = lookups_api::lookups_get(
        client.config(),
        lookups_api::LookupsGetParams { number: "+5215522222222".into(), product: None, idempotency_key: None },
    )
    .await?;
    println!("{} {}", found.country, found.lookup_id);

    // Verify a webhook: the RAW body, the X-Vinoc-Signature header and your signing secret.
    let (secret, raw_body, header) = ("whsec_...", br#"{"status":"delivered"}"#.as_slice(), "t=...,v1=...");
    let _event = Webhook::construct_event(secret, raw_body, header);
    Ok(())
}
```

Every operation of the spec is a function in `vinoc_omni::apis::<tag>_api` taking `client.config()` and a `*Params` struct
(`messages_api::messages_send(cfg, MessagesSendParams { .. })`). When the spec grows and the SDK is regenerated, new operations
appear without hand-written code. Complete programs are in [`examples/`](examples) (`cargo run --example flows`).

The functions return `Result<_, vinoc_omni::apis::Error<E>>`; `?` converts it into `vinoc_omni::Error` in any function that returns
`vinoc_omni::Result`. Optional fields that the API can also send as `null` are `Option<Option<T>>` (`None` omits the field,
`Some(None)` sends `null`).

## Authentication

```rust
Client::builder().api_key("SK...", "secret").build()?;   // HTTP Basic
Client::builder().bearer_token("token").build()?;        // Bearer
Client::from_env()?;                                     // VINOC_KEY_SID + VINOC_KEY_SECRET
```

Exactly one of key or token. Credentials are only sent to the host of the base URL, redirects are never followed, and the
secret never appears in `Debug` output of the client or its builder, in errors or in logs.

## Configuration

| Builder method | Default | Environment |
|---|---|---|
| `base_url(u)` | `https://omni.vinoc.mx/api/v1` | `VINOC_BASE_URL` (plain `http` is refused except for localhost) |
| `company_id(id)` -> `client.company_id()` | | `VINOC_COMPANY_ID` |
| `timeout(d)` per HTTP attempt | 30 s | |
| `connect_timeout(d)` | 10 s | |
| `max_retries(n)` (0 disables) | 3 | |
| `max_retry_delay(d)` | 30 s | |
| `auto_idempotency_key(bool)` | true | |
| `user_agent_suffix("MyApp/1.2")` | `vinoc-omni-rust/1.4.0 MyApp/1.2` | |
| `http_client(reqwest::Client)` (proxy, TLS roots, pool) | | |

## Retries

Installed in a `reqwest-middleware` layer under the generated calls, so every call benefits. Retried: 429, 500, 502, 503, 504 and
network errors/timeouts. A 429 is always retried; 5xx and network errors only when the request is safe to repeat (GET, HEAD, PUT,
DELETE, OPTIONS, or any request that carries an `Idempotency-Key`). The delay is `Retry-After` (seconds or HTTP date, capped at the
max delay) or exponential backoff with full jitter. The same `Idempotency-Key` is sent on every attempt.

## Idempotency

Every POST (generated calls and `raw`) gets an automatic UUID v4 `Idempotency-Key` unless you pass one (`idempotency_key: Some(..)`
on the call, or `RawOptions::idempotency_key`). `vinoc_omni::new_idempotency_key()` makes one you can store.

## Pagination

```rust
use vinoc_omni::{apis::numbers_api, paginate, Page};

let mut numbers = paginate(|cursor| async {
    let page = numbers_api::numbers_list(
        client.config(),
        numbers_api::NumbersListParams { ac: ac.clone(), routed_to: None, group: None, q: None, routing: None, limit: Some(100), cursor },
    )
    .await?;
    Ok(Page::new(page.data, page.next_cursor.flatten()))
})
.max_items(500);
while let Some(number) = numbers.next_item().await? {
    println!("{number}");
}
```

`paginate` works for every list endpoint. It is lazy, stops when `next_cursor` is empty, never loops on a repeated cursor and
supports `max_items`; `next_page`, `collect_all`, `into_stream` and `into_page_stream` (a `futures::Stream`) are also there.

## Errors

```rust
use vinoc_omni::{Error, ErrorKind};

match numbers_api::numbers_list(client.config(), params).await.map_err(Error::from) {
    Ok(page) => { /* ... */ }
    Err(Error::Api(api)) if api.kind == ErrorKind::RateLimit => tokio::time::sleep(api.retry_after.unwrap_or_default()).await,
    Err(Error::Api(api)) if api.kind == ErrorKind::InsufficientBalance => println!("top up: {:?}", api.top_up()),
    Err(Error::Api(api)) => println!("{} {} {:?}", api.status, api.code, api.request_id),
    Err(Error::Timeout(_)) | Err(Error::Connection(_)) => { /* the network */ }
    Err(other) => return Err(other),
}
```

`ErrorKind` is `Idempotency`, `InsufficientBalance`, `Validation` (`api.fields()`), `BadRequest`, `Authentication`, `Permission`,
`NotFound`, `Conflict`, `RateLimit`, `Server` or `Other`, chosen by the error `code` first and then by the status. `ApiError` has
`status`, `code`, `message`, `details`, `request_id`, `retry_after` and `headers`. A body that is not the error envelope maps by status
with code `http_<status>`.

## Webhooks

```rust
let event = Webhook::construct_event(&secret, raw_body, signature_header)?; // serde_json::Value
Webhook::is_valid(&secret, raw_body, signature_header);                      // bool
Webhook::sign(&secret, raw_body, unix_time);                                 // for tests and local simulators
```

Pass the RAW request body (bytes), never re-serialized JSON. Every `v1` value of the header is checked in constant time and
timestamps more than 5 minutes off are refused (`WebhookSignatureError` with reason `malformed`, `expired` or `mismatch`).

## Wait for a verification code

```rust
let code = client.wait_for_code(&ac, "PN4Q7M2XJ8VB", WaitOptions { timeout: Duration::from_secs(90), ..Default::default() }).await?;
```

Long-polls the next inbound SMS on a number you own. `Error::Timeout` when nothing arrives; `WaitOptions::matching(|msg| ..)` skips
messages without seeing any twice; `wait_for_message` returns the whole message.

## Endpoints newer than the SDK

```rust
let value = client.raw(reqwest::Method::GET, "/companies/AC.../something-new", RawOptions::default().query("limit", 10)).await?;
```

`raw` goes through the same authentication, retries, idempotency and error handling and returns decoded JSON.

## Development

`make sdk-rust` regenerates `src/generated` from `openapi/omni-public.json` (never edit it); `make sdk-test-rust` runs fmt, clippy,
the tests against an in-process mock server and the packaging check, all in Docker. Documentation: https://omni.vinoc.mx/docs/guides/sdks/.
