# SDK de Python para Vinoc Omni

Cliente oficial de Python para la API de [Vinoc Omni](https://omni.vinoc.mx): SMS, números, consultas (lookup), verificación y webhooks.
Python 3.9+, tipado (modelos pydantic v2), transporte urllib3.

## Instalación

```sh
pip install vinoc-omni
```

## Inicio rápido

```python
from vinoc_omni import VinocClient, SendMessageBody

client = VinocClient(api_key=("SK...", "tu-secreto"))   # o define VINOC_KEY_SID / VINOC_KEY_SECRET
ac = "AC..."                                             # el id de tu empresa

# Enviar un SMS (la Idempotency-Key se agrega sola)
client.messages.messages_send(ac=ac, send_message_body=SendMessageBody(to="+5215522222222", body="Hola"))

# Comprar un número: busca y después compra
from vinoc_omni import PurchaseBody
disponibles = client.numbers.numbers_available(ac=ac, country="MX")
client.numbers.numbers_purchase(ac=ac, purchase_body=PurchaseBody(e164=disponibles.data[0].e164))

# Lookup
info = client.lookups.lookups_get(number="+5215522222222")

# Verificar un webhook (pasa el cuerpo CRUDO)
from vinoc_omni import Webhook
evento = Webhook.construct_event(secreto, cuerpo_crudo, request.headers["X-Vinoc-Signature"])
```

Cada operación de la API está disponible como `client.<tag>.<operación>(...)`, por ejemplo `client.messages.messages_send` o
`client.numbers.numbers_list`. `client.tags` lista los tags y `client.api("MessagesApi")` devuelve un objeto de API por nombre de clase.

## Autenticación

```python
VinocClient(api_key=("SK...", "secreto"))            # HTTP Basic
VinocClient(api_key={"sid": "SK...", "secret": "secreto"})
VinocClient(bearer_token="...")                       # Authorization: Bearer
VinocClient()                                         # VINOC_KEY_SID + VINOC_KEY_SECRET
```

Pasa exactamente uno: `api_key` o `bearer_token`. `VINOC_COMPANY_ID` se expone como `client.company_id`; los métodos generados siguen recibiendo la empresa (`ac`) de forma explícita.

## Configuración

| opción | valor por defecto |
|---|---|
| `base_url` (o `VINOC_BASE_URL`) | `https://omni.vinoc.mx/api/v1` |
| `timeout` | 30 s |
| `connect_timeout` | 10 s |
| `max_retries` | 3 (0 lo desactiva) |
| `max_retry_delay` | 30 s |
| `auto_idempotency_key` | `True` |
| `user_agent_suffix` | ninguno (`vinoc-omni-python/1.4.0 MiApp/1.2`) |
| `logger` | ninguno: un `logging.Logger` o una función que recibe un dict; nunca registra Authorization ni cuerpos |
| `verify_ssl`, `proxy` | `True`, ninguno |

`repr(client)` nunca imprime credenciales. Usa `with VinocClient(...) as client:` o `client.close()`.

## Reintentos

Se reintentan 429, 500, 502, 503, 504, errores de conexión y timeouts hasta `max_retries` veces, respetando `Retry-After`
(segundos o fecha HTTP, con tope `max_retry_delay`) y, si no existe, con espera exponencial con jitter completo. El 429 siempre se reintenta;
los 5xx y errores de red solo cuando la petición es segura de repetir (GET/HEAD/PUT/DELETE/OPTIONS, o cualquiera con `Idempotency-Key`).
Al agotarse los intentos se lanza el error tipado.

## Idempotencia

Todo POST lleva una `Idempotency-Key` (UUID v4), la misma en cada reintento de una llamada. Pasa la tuya con `idempotency_key="..."` en los
métodos generados que la declaran (o el header `Idempotency-Key` con `raw`). Una respuesta repetida trae `Idempotent-Replayed: true`
(`client.raw_response(...).idempotent_replayed`, o las variantes generadas `*_with_http_info`).

## Paginación

```python
from vinoc_omni import paginate, paginate_pages

for numero in paginate(client.numbers.numbers_list, ac=ac, limit=100, max_items=500):
    ...
for pagina in paginate_pages(client.numbers.numbers_list, ac=ac):
    ...
```

Funciona con cualquier endpoint de lista (`{data, next_cursor}`), de forma perezosa y sin ciclos si el cursor se repite.

## Errores

`VinocError` > `ApiError` (`status`, `code`, `message`, `details`, `request_id`, `retry_after`, `headers`) con
`IdempotencyError`, `InsufficientBalanceError` (`.top_up`), `ValidationError` (`.fields`), `BadRequestError`,
`AuthenticationError`, `PermissionError`, `NotFoundError`, `ConflictError`, `RateLimitError`, `ServerError`.
También `VinocConnectionError`, `VinocTimeoutError` y `WebhookSignatureError` (`.reason`: `malformed|expired|mismatch`).

## Códigos OTP (long poll)

```python
codigo = client.wait_for_code(ac, "+5215511111111", timeout=120)     # o client.numbers.wait_for_code(...)
msg = client.wait_for_message(ac, pn, match=r"verificación", timeout=60)
```

Lanza `VinocTimeoutError` si no llega ningún mensaje (que coincida) a tiempo.

## Novedades de 1.1: Clave, enlaces cortos, flujos, llamadas, enmascaramiento

Cada recurso de la especificación pública es una API generada en el cliente; la 1.1 agrega estas etiquetas:

| Recurso | Acceso |
|---|---|
| Omni Clave (verificación, OTP) | `clave` (`verify` se conserva como alias) |
| Enlaces cortos | `short_links` |
| Omni Velo (enmascaramiento de números) | `masking` |
| Flujos (Cauce) | `flows` |
| Llamadas | `calls` |
| OAuth (registro de clientes, token, revocación) | `oauth` |

Cualquier clase generada también se alcanza por nombre con `client.api(...)`. Las listas
aceptan `limit` de 1 a 200 (por omisión 50; un valor mayor se limita a 200). Cero, negativos o valores no numéricos responden `400 invalid_limit`, que
se lanza como el error de petición inválida con `code == "invalid_limit"`. Continúa con `next_cursor` (los ayudantes de paginación lo hacen por ti).
Archivos ejecutables: los ejemplos `clave`, `short-link` y `events` en `examples/`.

```python
v = client.clave.verifications_create(ac=ac, verification_create=VerificationCreate(to="+5215512345678", code_length=6))
r = client.clave.verification_check(ac=ac, id=v.id, verification_check_body=VerificationCheckBody(code="123456"))  # r.valid
link = client.short_links.short_links_create(ac=ac, create_short_link_body=CreateShortLinkBody(url="https://example.com/offer"))  # link.short_url
```

## Webhooks

`Webhook.verify(secreto, cuerpo_crudo, header, tolerance=300)` lanza `WebhookSignatureError`; `Webhook.is_valid(...)` devuelve un bool;
`Webhook.sign(secreto, cuerpo, t)` sirve para pruebas; `Webhook.construct_event(...)` verifica y luego interpreta el JSON.

## Salida de emergencia

`client.raw("GET", "/companies/AC.../algo", query={...})` usa la misma autenticación, reintentos y errores, y devuelve JSON.

## Regeneración

`vinoc_omni/generated` lo genera `make sdk-python`; no lo edites. Todo lo demás está escrito a mano.

## Licencia

MIT
