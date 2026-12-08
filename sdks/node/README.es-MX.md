# @vinoc/omni

SDK oficial de Node.js / TypeScript para la API de [Vinoc Omni](https://omni.vinoc.mx): SMS, números, consultas (lookups), verificación y webhooks.
Sin dependencias en tiempo de ejecución (usa `fetch` global y `node:crypto`), ESM, con tipos completos. Requiere Node 18 o superior.

English: [README.md](./README.md)

## Instalación

```sh
npm install @vinoc/omni
```

## Inicio rápido

```ts
import { VinocClient, Webhook } from '@vinoc/omni';

const client = new VinocClient({ apiKey: { sid: process.env.VINOC_KEY_SID!, secret: process.env.VINOC_KEY_SECRET! } });
const ac = 'AC123'; // el id de tu empresa

// Enviar un SMS
await client.messages.messagesSend({
  ac,
  sendMessageBody: { to: '+5215512345678', body: 'Hola desde Vinoc Omni' },
});

// Comprar un número
await client.numbers.numbersPurchase({ ac, purchaseBody: { e164: '+5215500000000' } });

// Consultar un número
const info = await client.lookups.lookupsCompanyGet({ ac, number: '+5215512345678' });

// Verificar un webhook (usa el cuerpo CRUDO, nunca un objeto ya interpretado)
const event = Webhook.constructEvent(process.env.WEBHOOK_SECRET!, rawBody, req.headers['x-vinoc-signature'] as string);
```

Hay ejemplos ejecutables en [`examples/`](./examples).

## Autenticación

```ts
new VinocClient({ apiKey: { sid: 'SK...', secret: '...' } }); // HTTP Basic
new VinocClient({ bearerToken: '...' });                       // Authorization: Bearer
new VinocClient();                                              // VINOC_KEY_SID + VINOC_KEY_SECRET
```

Pasa exactamente una de las dos: `apiKey` o `bearerToken`. `VINOC_BASE_URL` cambia la URL base y `VINOC_COMPANY_ID` queda en `client.companyId`.
Las credenciales nunca se imprimen: `String(client)`, `util.inspect` y el logger muestran `***`.

## Configuración

| opción | valor por omisión | |
|---|---|---|
| `baseUrl` | `https://omni.vinoc.mx/api/v1` | se quita la diagonal final |
| `timeout` | `30000` | ms, toda la petición |
| `maxRetries` | `3` | `0` desactiva los reintentos |
| `maxRetryDelay` | `30000` | ms, tope de cualquier espera |
| `autoIdempotencyKey` | `true` | agrega llave a todo POST que no la traiga |
| `userAgentSuffix` | | `vinoc-omni-node/1.3.0 MiApp/1.2` |
| `logger` | | `(evento) => void`; sin secretos ni cuerpos |
| `fetch` | `fetch` global | implementación propia |

Todas las clases generadas están disponibles sin código extra: `client.messages`, `client.numbers`, `client.lookups`, `client.billing`,
`client.verify`, `client.webhooks`... y, para cualquier clase (incluso las que aparezcan al regenerar), `client.api(AlgunaApi)`.
`client.raw(método, ruta, { query, body, headers })` envía cualquier petición por el mismo transporte y devuelve el JSON decodificado.

## Reintentos

Se reintentan HTTP 429, 500, 502, 503, 504 y los errores de conexión o tiempo agotado, dentro del transporte, así que toda llamada generada
los recibe. El 429 siempre se reintenta; los 5xx y errores de red solo en GET/HEAD/PUT/DELETE/OPTIONS o si la petición lleva `Idempotency-Key`.
La espera es `Retry-After` (con tope) o retroceso exponencial con jitter completo. Al agotarse los reintentos se lanza el error tipado.

## Idempotencia

Todo POST recibe automáticamente un `Idempotency-Key` (el mismo en cada intento de una llamada), así que normalmente no pasas nada.
Para repetir la misma operación entre llamadas o procesos, pasa tu propia llave con `idempotencyKey: newIdempotencyKey()` (guárdala): la llave explícita siempre gana.

## Paginación

```ts
for await (const n of paginate((cursor) => client.numbers.numbersList({ ac, limit: 100, cursor }), { maxItems: 500 })) { ... }
```

`paginatePages` entrega páginas completas. Sirve para cualquier endpoint `{data, next_cursor}` y se detiene con un cursor vacío o repetido.

## Errores

`VinocError` > `ApiError` (`status`, `code`, `message`, `details`, `requestId`, `retryAfter`, `headers`) con las subclases
`IdempotencyError`, `InsufficientBalanceError` (`topUp`), `ValidationError` (`fields`), `BadRequestError`, `AuthenticationError`,
`PermissionError`, `NotFoundError`, `ConflictError`, `RateLimitError`, `ServerError`. Las fallas de red lanzan `VinocConnectionError`, el
tiempo agotado `VinocTimeoutError` y una firma de webhook inválida `WebhookSignatureError` (`reason`: `malformed | expired | mismatch`).

## Código OTP (long poll)

```ts
const code = await client.waitForCode(ac, '+5215500000000', { timeout: 90_000 });
const msg = await client.waitForMessage(ac, pn, { match: /Vinoc/, since: ultimoMoId });
```

Usa `client.raw` (`GET /companies/{ac}/numbers/{pn}/messages:wait`), 25 s por consulta y 120 s en total por omisión. Al vencer lanza
`VinocTimeoutError`. También existen como funciones: `waitForMessage(client, ...)` y `waitForCode(client, ...)`.

## Novedades de 1.1: Clave, enlaces cortos, flujos, llamadas, enmascaramiento

Cada recurso de la especificación pública es una API generada en el cliente; la 1.1 agrega estas etiquetas:

| Recurso | Acceso |
|---|---|
| Omni Clave (verificación, OTP) | `clave` (`verify` se conserva como alias) |
| Enlaces cortos | `shortLinks` |
| Omni Velo (enmascaramiento de números) | `masking` |
| Flujos (Cauce) | `flows` |
| Llamadas | `calls` |
| OAuth (registro de clientes, token, revocación) | `oauth` |

Cualquier clase generada también se alcanza por nombre con `client.api(...)`. Las listas
aceptan `limit` de 1 a 200 (por omisión 50; un valor mayor se limita a 200). Cero, negativos o valores no numéricos responden `400 invalid_limit`, que
se lanza como el error de petición inválida con `code == "invalid_limit"`. Continúa con `next_cursor` (los ayudantes de paginación lo hacen por ti).
Archivos ejecutables: los ejemplos `clave`, `short-link` y `events` en `examples/`.

```ts
const v = await client.clave.verificationsCreate({ ac, verificationCreate: { to: '+5215512345678', codeLength: 6 } });
const r = await client.clave.verificationCheck({ ac, id: v.id, verificationCheckBody: { code: '123456' } }); // r.valid
const link = await client.shortLinks.shortLinksCreate({ ac, createShortLinkBody: { url: 'https://example.com/offer' } }); // link.shortUrl
```

## Webhooks

`Webhook.verify(secreto, cuerpoCrudo, encabezado, { tolerance = 300, now })` lanza `WebhookSignatureError`; `Webhook.isValid` devuelve un booleano;
`Webhook.sign(secreto, cuerpo, t)` sirve para pruebas; `Webhook.constructEvent` verifica y luego interpreta el JSON.

## Regeneración

`src/generated` se genera con `make sdk-node` a partir de `openapi/omni-public.json`; no lo edites. Todo lo demás está escrito a mano.

## Licencia

MIT
