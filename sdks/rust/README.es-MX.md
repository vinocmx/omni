# SDK de Vinoc Omni para Rust

SDK oficial de Rust para la API de [Vinoc Omni](https://omni.vinoc.mx): SMS, números, consultas (lookups), verificación, flujos y webhooks.
Combina un **cliente tipado generado** para todas las operaciones (`vinoc_omni::apis`, `vinoc_omni::models`) con una capa pequeña
escrita a mano: autenticación, reintentos, llaves de idempotencia automáticas, errores tipados, paginación, verificación de webhooks y un
ayudante de long-poll para códigos OTP.

Asíncrono (Tokio). Compilado y probado con la versión estable actual de Rust (1.96).

## Instalación

```sh
cargo add vinoc-omni tokio --features tokio/macros,tokio/rt-multi-thread
```

o en `Cargo.toml`:

```toml
[dependencies]
vinoc-omni = "1.4"
tokio = { version = "1", features = ["macros", "rt-multi-thread"] }
```

TLS usa rustls por defecto. Para usar la biblioteca TLS de la plataforma:
`vinoc-omni = { version = "1.4", default-features = false, features = ["native-tls"] }`.

## Inicio rápido

```rust
use vinoc_omni::apis::{lookups_api, messages_api, numbers_api};
use vinoc_omni::models::{PurchaseBody, SendMessageBody};
use vinoc_omni::{Client, Error, Webhook};

#[tokio::main]
async fn main() -> Result<(), Error> {
    // Credenciales de VINOC_KEY_SID / VINOC_KEY_SECRET, empresa de VINOC_COMPANY_ID.
    let client = Client::from_env()?;
    let ac = client.company_id().expect("VINOC_COMPANY_ID").to_string();

    // Enviar un SMS. El SDK agrega una Idempotency-Key (la misma en cada reintento); `idempotency_key: Some(..)` la reemplaza.
    messages_api::messages_send(
        client.config(),
        messages_api::MessagesSendParams {
            ac: ac.clone(),
            send_message_body: SendMessageBody::new("Tu código es 123456".into(), "+5215522222222".into()),
            idempotency_key: None,
        },
    )
    .await?;

    // Comprar un número.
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

    // Consultar un número.
    let found = lookups_api::lookups_get(
        client.config(),
        lookups_api::LookupsGetParams { number: "+5215522222222".into(), product: None, idempotency_key: None },
    )
    .await?;
    println!("{} {}", found.country, found.lookup_id);

    // Verificar un webhook: el cuerpo CRUDO, el encabezado X-Vinoc-Signature y tu secreto de firma.
    let (secret, raw_body, header) = ("whsec_...", br#"{"status":"delivered"}"#.as_slice(), "t=...,v1=...");
    let _event = Webhook::construct_event(secret, raw_body, header);
    Ok(())
}
```

Cada operación de la especificación es una función de `vinoc_omni::apis::<tag>_api` que recibe `client.config()` y una estructura
`*Params` (`messages_api::messages_send(cfg, MessagesSendParams { .. })`). Cuando la especificación crece y se regenera el SDK, las
operaciones nuevas aparecen sin código escrito a mano. Hay programas completos en [`examples/`](examples) (`cargo run --example flows`).

Las funciones devuelven `Result<_, vinoc_omni::apis::Error<E>>`; con `?` se convierte en `vinoc_omni::Error` dentro de cualquier función
que devuelva `vinoc_omni::Result`. Los campos opcionales que la API también puede enviar como `null` son `Option<Option<T>>`
(`None` omite el campo, `Some(None)` envía `null`).

## Autenticación

```rust
Client::builder().api_key("SK...", "secret").build()?;   // HTTP Basic
Client::builder().bearer_token("token").build()?;        // Bearer
Client::from_env()?;                                     // VINOC_KEY_SID + VINOC_KEY_SECRET
```

Exactamente una: llave o token. Las credenciales solo se envían al host de la URL base, nunca se siguen redirecciones y el secreto
no aparece en la salida `Debug` del cliente ni de su builder, ni en errores ni en logs.

## Configuración

| Método del builder | Valor por defecto | Variable de entorno |
|---|---|---|
| `base_url(u)` | `https://omni.vinoc.mx/api/v1` | `VINOC_BASE_URL` (`http` sin cifrar se rechaza salvo en localhost) |
| `company_id(id)` -> `client.company_id()` | | `VINOC_COMPANY_ID` |
| `timeout(d)` por intento HTTP | 30 s | |
| `connect_timeout(d)` | 10 s | |
| `max_retries(n)` (0 desactiva) | 3 | |
| `max_retry_delay(d)` | 30 s | |
| `auto_idempotency_key(bool)` | true | |
| `user_agent_suffix("MiApp/1.2")` | `vinoc-omni-rust/1.4.0 MiApp/1.2` | |
| `http_client(reqwest::Client)` (proxy, raíces TLS, pool) | | |

## Reintentos

Están en una capa de `reqwest-middleware` debajo de las llamadas generadas, así que todas se benefician. Se reintenta: 429, 500, 502,
503, 504 y errores o tiempos de espera de red. Un 429 siempre se reintenta; los 5xx y errores de red solo cuando es seguro repetir la
petición (GET, HEAD, PUT, DELETE, OPTIONS, o cualquiera que lleve `Idempotency-Key`). La espera es `Retry-After` (segundos o fecha HTTP,
con tope en la espera máxima) o retroceso exponencial con jitter completo. La misma `Idempotency-Key` se envía en cada intento.

## Idempotencia

Todo POST (llamadas generadas y `raw`) recibe una `Idempotency-Key` UUID v4 automática, salvo que pases una (`idempotency_key: Some(..)`
en la llamada, o `RawOptions::idempotency_key`). `vinoc_omni::new_idempotency_key()` genera una que puedes guardar.

## Paginación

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

`paginate` sirve para cualquier endpoint de lista. Es perezoso, se detiene cuando `next_cursor` está vacío, nunca da vueltas con un cursor
repetido y admite `max_items`; también existen `next_page`, `collect_all`, `into_stream` e `into_page_stream` (un `futures::Stream`).

## Errores

```rust
use vinoc_omni::{Error, ErrorKind};

match numbers_api::numbers_list(client.config(), params).await.map_err(Error::from) {
    Ok(page) => { /* ... */ }
    Err(Error::Api(api)) if api.kind == ErrorKind::RateLimit => tokio::time::sleep(api.retry_after.unwrap_or_default()).await,
    Err(Error::Api(api)) if api.kind == ErrorKind::InsufficientBalance => println!("recarga: {:?}", api.top_up()),
    Err(Error::Api(api)) => println!("{} {} {:?}", api.status, api.code, api.request_id),
    Err(Error::Timeout(_)) | Err(Error::Connection(_)) => { /* la red */ }
    Err(other) => return Err(other),
}
```

`ErrorKind` es `Idempotency`, `InsufficientBalance`, `Validation` (`api.fields()`), `BadRequest`, `Authentication`, `Permission`,
`NotFound`, `Conflict`, `RateLimit`, `Server` u `Other`, elegido primero por el `code` del error y luego por el estado. `ApiError` tiene
`status`, `code`, `message`, `details`, `request_id`, `retry_after` y `headers`. Un cuerpo que no es el sobre de error se clasifica por
estado con código `http_<estado>`.

## Webhooks

```rust
let event = Webhook::construct_event(&secret, raw_body, signature_header)?; // serde_json::Value
Webhook::is_valid(&secret, raw_body, signature_header);                      // bool
Webhook::sign(&secret, raw_body, unix_time);                                 // para pruebas y simuladores locales
```

Pasa el cuerpo CRUDO de la petición (bytes), nunca JSON reserializado. Se revisa en tiempo constante cada valor `v1` del encabezado y se
rechazan marcas de tiempo con más de 5 minutos de diferencia (`WebhookSignatureError` con motivo `malformed`, `expired` o `mismatch`).

## Esperar un código de verificación

```rust
let code = client.wait_for_code(&ac, "PN4Q7M2XJ8VB", WaitOptions { timeout: Duration::from_secs(90), ..Default::default() }).await?;
```

Hace long-poll del siguiente SMS entrante de un número tuyo. `Error::Timeout` si no llega nada; `WaitOptions::matching(|msg| ..)` omite
mensajes sin ver ninguno dos veces; `wait_for_message` devuelve el mensaje completo.

## Endpoints más nuevos que el SDK

```rust
let value = client.raw(reqwest::Method::GET, "/companies/AC.../something-new", RawOptions::default().query("limit", 10)).await?;
```

`raw` pasa por la misma autenticación, reintentos, idempotencia y manejo de errores, y devuelve JSON decodificado.

## Desarrollo

`make sdk-rust` regenera `src/generated` a partir de `openapi/omni-public.json` (no lo edites); `make sdk-test-rust` corre fmt, clippy,
las pruebas contra un servidor simulado en proceso y la revisión de empaquetado, todo en Docker. Documentación: https://omni.vinoc.mx/docs/es-mx/guides/sdks/.
