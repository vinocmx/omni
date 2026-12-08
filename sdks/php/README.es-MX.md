# SDK de PHP de Vinoc Omni

Cliente oficial de PHP para la API de [Vinoc Omni](https://omni.vinoc.mx): SMS, números, consultas (lookups) y webhooks.
PHP 8.1 o superior, sobre Guzzle 7. `src/Generated` se genera a partir de la especificación OpenAPI; la capa escrita a mano
agrega autenticación, reintentos, idempotencia, errores tipados, paginación, verificación de webhooks y espera de códigos OTP.

## Instalación

```sh
composer require vinoc/omni
```

La versión del paquete es la etiqueta (tag), igual a `sdks/VERSION` (MAJOR.MINOR coincide con la versión de la especificación).

## Inicio rápido

```php
use Vinoc\Omni\VinocClient;
use Vinoc\Omni\Generated\Model\SendMessageBody;
use Vinoc\Omni\Generated\Model\PurchaseBody;
use Vinoc\Omni\Webhook;

$client = new VinocClient([
    'apiKey' => ['sid' => 'SK...', 'secret' => '...'],   // o define VINOC_KEY_SID / VINOC_KEY_SECRET
]);
$ac = 'AC...'; // id de la empresa (también $client->companyId con VINOC_COMPANY_ID)

// Enviar un SMS (el Idempotency-Key se agrega automáticamente)
$client->messages->messagesSend($ac, new SendMessageBody([
    'from' => '+5215511111111', 'to' => '+5215522222222', 'body' => 'Hola',
]));

// Comprar un número
$libre = $client->numbers->numbersAvailable($ac, 'MX')->getData()[0];
$client->numbers->numbersPurchase($ac, new PurchaseBody(['e164' => $libre->getE164()]));

// Lookup
$info = $client->lookups->lookupsCompanyGet($ac, '+5215522222222');

// Verificar un webhook (cuerpo CRUDO, nunca el ya decodificado)
$event = Webhook::constructEvent($secret, file_get_contents('php://input'), $_SERVER['HTTP_X_VINOC_SIGNATURE'] ?? '');
```

Más ejemplos en [`examples/`](examples).

## Todas las operaciones, sin código extra

Cada etiqueta de la especificación tiene una clase generada (`MessagesApi`, `NumbersApi`, `SenderPoolsApi`, ...). Se accede como
propiedades (`$client->messages`, `$client->senderPools`), por nombre de etiqueta o por clase: `$client->api('numbers')`,
`$client->api(NumbersApi::class)`. Se descubren desde `src/Generated/Api`, así que al regenerar la especificación no hay que
hacer nada a mano. Todas comparten un mismo cliente Guzzle: autenticación, reintentos, idempotencia y mapeo de errores aplican a cada llamada.

## Autenticación y configuración

Pasa exactamente uno: `apiKey` (`['sid' => ..., 'secret' => ...]`, HTTP Basic) o `bearerToken`. Si no pasas ninguno, el cliente
lee `VINOC_KEY_SID` y `VINOC_KEY_SECRET`.

| opción | valor por omisión | notas |
|---|---|---|
| `baseUrl` | `https://omni.vinoc.mx/api/v1` | variable `VINOC_BASE_URL`; se quita la diagonal final |
| `timeout` | 30 | segundos, solicitud completa |
| `connectTimeout` | 10 | segundos |
| `maxRetries` | 3 | `0` desactiva los reintentos |
| `maxRetryDelay` | 30 | segundos, tope de cualquier espera |
| `autoIdempotencyKey` | true | agrega `Idempotency-Key` a cada POST |
| `appName` / `userAgentSuffix` | ninguno | `vinoc-omni-php/1.3.0 MiApp/1.2` |
| `logger` | ninguno | `callable(string $message, array $context)` u objeto con `debug()` (PSR-3); nunca se registran `Authorization` ni cuerpos |
| `sleeper`, `jitter`, `handler` | | espera, jitter y handler base de Guzzle inyectables (pruebas) |

`(string) $client`, `print_r` y `var_dump` muestran `***` en lugar de las credenciales; el cliente no se puede serializar.

## Reintentos

Se reintentan 429, 500, 502, 503 y 504, y los errores de conexión o de tiempo de espera. Un 429 siempre se reintenta; los 5xx y
errores de red solo cuando la solicitud se puede repetir sin riesgo (GET/HEAD/PUT/DELETE/OPTIONS, o cualquier solicitud con
`Idempotency-Key`). La espera es el encabezado `Retry-After` (segundos o fecha HTTP, con tope `maxRetryDelay`); si no existe,
retroceso exponencial con jitter completo: `random(0, min(maxRetryDelay, 0.5 * 2^intento))`. Los reintentos son síncronos,
también en las variantes `*Async` generadas.

## Idempotencia

Cada POST recibe un `Idempotency-Key` UUID v4, salvo que tú pongas uno; se usa la misma llave en todos los intentos de una llamada.
Para usar la tuya, pásala en el argumento opcional `$idempotency_key` de la operación generada (o `idempotencyKey` en `raw()`); siempre tiene prioridad.
`$client->rawResponse(...)` expone encabezados como `idempotent-replayed`; los métodos generados `*WithHttpInfo` también los devuelven.

## Paginación

```php
use Vinoc\Omni\Pagination\Paginator;

foreach (Paginator::paginate(fn (?string $cursor) => $client->messages->messagesList($ac, 100, $cursor)) as $message) {
    echo $message->getId(), "\n";
}
// Paginator::pages($call) devuelve páginas completas; opciones: cursor, maxItems, maxPages. `$client->paginate(...)` es lo mismo.
```

Es perezosa, se detiene cuando `next_cursor` viene vacío y nunca entra en ciclo con un cursor repetido.

## Errores

Todos los fallos extienden `Vinoc\Omni\Errors\VinocError`. Las respuestas HTTP son `ApiError` con `status`, `errorCode` (el `code`
de la API; `code` ya lo usa `Exception`), `getMessage()`, `details`, `requestId`, `retryAfter` y `headers`.

| nombre canónico | clase | cuándo |
|---|---|---|
| `VinocError` | `VinocError` | cualquier fallo del SDK |
| `ApiError` | `ApiError` | otras respuestas HTTP |
| `IdempotencyError` | `IdempotencyError` | códigos `idempotency_*` |
| `InsufficientBalanceError` | `InsufficientBalanceError` | `insufficient_balance` (`topUp()`) |
| `ValidationError` | `ValidationError` | 422 `validation_error` (`fields()`) |
| `BadRequestError` | `BadRequestError` | otros 400 |
| `AuthenticationError` | `AuthenticationError` | 401 |
| `PermissionError` | `PermissionError` | 403 |
| `NotFoundError` | `NotFoundError` | 404 |
| `ConflictError` | `ConflictError` | otros 409 |
| `RateLimitError` | `RateLimitError` | 429 |
| `ServerError` | `ServerError` | >= 500 |
| `ConnectionError` | `VinocConnectionError` | fallo de red |
| `TimeoutError` | `VinocTimeoutError` | se agotó el tiempo de la solicitud o de la espera |
| `WebhookSignatureError` | `WebhookSignatureError` | firma inválida (`reason`: malformed, expired, mismatch) |

Los errores de las llamadas generadas son estos errores tipados, nunca el `ApiException` generado.

## Espera de OTP (long poll)

```php
$code = $client->waitForCode($ac, 'PN...', ['timeout' => 120]);           // primer candidato OTP o \d{4,8} en el cuerpo
$msg  = $client->waitForMessage($ac, 'PN...', ['match' => '/Vinoc/', 'since' => 'MO...']);
```

Cada solicitud pide `min(pollTimeout=25, restante)` segundos; un mensaje que no coincide mueve `since` a su id. Al agotarse el
`timeout` total (120 s por omisión) se lanza `VinocTimeoutError`. También disponible como `Vinoc\Omni\NumbersWait`.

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

```php
$v = $client->clave->verificationsCreate($ac, new VerificationCreate(['to' => '+5215512345678', 'code_length' => 6]));
$r = $client->clave->verificationCheck($ac, $v->getId(), new VerificationCheckBody(['code' => '123456'])); // $r->getValid()
$link = $client->shortLinks->shortLinksCreate($ac, new CreateShortLinkBody(['url' => 'https://example.com/offer'])); // $link->getShortUrl()
```

## Webhooks

`Webhook::verify` (lanza excepción), `isValid` (booleano), `constructEvent` (verifica y decodifica) y `sign` (para pruebas).
Encabezado `X-Vinoc-Signature: t=<unix>,v1=<hex>`; HMAC-SHA256 sobre `"<t>.<cuerpo crudo>"`; tolerancia de 300 s (`['tolerance' => 300]`).

## Salida de emergencia

`$client->raw('GET', '/companies/AC.../algo', ['query' => [...], 'body' => [...], 'headers' => [...]])` usa el mismo transporte y
devuelve JSON decodificado.

## Regeneración

`src/Generated` lo genera `make sdk-php`; no lo edites. Pruebas: `sh sdks/scripts/sdks.sh test php` (solo con Docker).

Licencia: MIT.
