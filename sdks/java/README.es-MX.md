# SDK de Vinoc Omni para Java

Cliente Java oficial de la API de [Vinoc Omni](https://omni.vinoc.mx): SMS, numeros, consultas (lookups), verificacion y webhooks.
Java 11+, sobre OkHttp y Gson. El cliente tipado de `mx.vinoc.omni.generated` se genera a partir de la especificacion OpenAPI; la
capa escrita a mano (`mx.vinoc.omni`) agrega autenticacion, reintentos, idempotencia, errores tipados, paginacion, verificacion de
webhooks y la espera larga (long-poll) para codigos OTP.

English: [README.md](README.md)

## Instalacion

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

## Inicio rapido

```java
import mx.vinoc.omni.*;
import mx.vinoc.omni.generated.model.*;

try (VinocClient client = VinocClient.builder().apiKey("SK...", "secreto").build()) {
  String ac = "AC...";                                    // el id de tu empresa

  // Enviar un SMS (el SDK agrega un Idempotency-Key y lo conserva en los reintentos; pasa el tuyo como ultimo argumento para controlarlo)
  client.messages().messagesSend(ac,
      new SendMessageBody().to("+5215512345678").body("Hola"), null);

  // Comprar un numero
  AvailableNumbers found = client.numbers().numbersAvailable(ac, "MX", null, null, null, "5", null);
  client.numbers().numbersPurchase(ac, new PurchaseBody(/* el numero elegido */), null);

  // Consulta (lookup)
  LookupResponse info = client.lookups().lookupsCompanyGet(ac, "+5215512345678", null, null);
}
```

Verificar un webhook (siempre con el cuerpo CRUDO, nunca un objeto re-serializado):

```java
JsonObject event = Webhook.constructEvent(secret, rawBody, request.getHeader("X-Vinoc-Signature"));
```

Mas ejemplos en [`examples/`](examples): `SendSms`, `BuyNumber`, `Lookup`, `VerifyWebhook`, `OtpWait`, `Paginate` (la compilacion los verifica).

## Autenticacion y configuracion

```java
VinocClient.builder()
    .apiKey("SK...", "secreto")         // HTTP Basic; o .bearerToken("...") (solo uno)
    .baseUrl("https://omni.vinoc.mx/api/v1")   // valor por omision
    .timeout(Duration.ofSeconds(30))    // por intento (lectura/escritura); connectTimeout: 10 s
    .maxRetries(3)                      // 0 desactiva los reintentos
    .maxRetryDelay(Duration.ofSeconds(30))
    .autoIdempotencyKey(true)
    .userAgentSuffix("MiApp/1.2")       // vinoc-omni-java/1.3.0 MiApp/1.2
    .logger(System.out::println)        // solo metodo, ruta y estado: nunca credenciales ni cuerpos
    .httpClient(miOkHttpClient)         // proxy / TLS: el SDK deriva de este cliente
    .build();
```

Sin credenciales explicitas se leen `VINOC_KEY_SID` y `VINOC_KEY_SECRET`; `VINOC_BASE_URL` cambia la URL base y `VINOC_COMPANY_ID`
queda en `client.companyId()` (los metodos generados siguen recibiendo el id de empresa de forma explicita). El `toString()` del
cliente y del builder nunca imprime credenciales.

Todas las clases generadas estan disponibles sin codigo adicional: `client.api(CampaignsApi.class)` o `client.api("Campaigns")`.
`client.apiClient()` devuelve el `ApiClient` generado ya configurado.

## Reintentos

Se reintenta: HTTP 429, 500, 502, 503, 504 y errores de red o timeouts. El 429 siempre se reintenta; los 5xx y errores de red solo
con GET/HEAD/PUT/DELETE/OPTIONS o cuando la peticion lleva `Idempotency-Key`. La espera es el `Retry-After` (segundos o fecha HTTP,
con tope en `maxRetryDelay`); si no existe, retroceso exponencial con jitter completo: `random(0, min(maxRetryDelay, 0.5 s * 2^intento))`.
Ocurre dentro de un interceptor de OkHttp, de modo que toda llamada generada se beneficia.

## Idempotencia

Cada POST recibe un `Idempotency-Key` (UUID v4) de forma automatica, tambien con los metodos generados: pasa `null` en su argumento
opcional `idempotencyKey`. La misma llave se envia en todos los reintentos de una llamada. Para controlarla, pasa la tuya (8-128
caracteres de `[A-Za-z0-9-_.:]`, p. ej. `Idempotency.newKey()` guardada con tu pedido); tiene prioridad sobre la automatica.
`Idempotent-Replayed: true` se consulta con `client.raw().send(...).idempotentReplayed()` o con las variantes `*WithHttpInfo` generadas.

## Paginacion

```java
Paginator<Object> todos = Paginator.paginate(cursor -> client.numbers().numbersList(ac, null, null, null, null, 100, cursor), Object.class);
for (Object n : todos) { ... }                     // perezoso, una pagina a la vez
todos.stream().limit(10).forEach(System.out::println);
for (List<Object> pagina : todos.pages()) { ... }   // por pagina
todos.maxItems(500).toList();
```

Sirve para cualquier lista `{data, next_cursor}` (modelos generados, `JsonObject`, `Map`). Se detiene con un cursor nulo, vacio o
repetido. `client.raw().paginate("/ruta", query)` hace lo mismo sobre JSON crudo.

## Errores

Todos los fallos son `mx.vinoc.omni.errors.VinocException` (sin verificar) y se lanzan directamente desde las llamadas generadas:

| Clase | Cuando |
|---|---|
| `VinocApiException` | cualquier respuesta HTTP de error (`status()`, `code()`, `getMessage()`, `details()`, `requestId()`, `retryAfter()`, `headers()`) |
| `IdempotencyException` | `idempotency_key_required`, `invalid_idempotency_key`, `idempotency_key_reuse`, `idempotency_in_progress` |
| `InsufficientBalanceException` | `insufficient_balance` (`topUp()`) |
| `ValidationException` | 422 `validation_error` (`fields()`) |
| `BadRequestException`, `AuthenticationException`, `PermissionDeniedException`, `NotFoundException`, `ConflictException`, `RateLimitException`, `ServerException` | 400, 401, 403, 404, 409, 429, 5xx |
| `VinocConnectionException`, `VinocTimeoutException` | falla de red, timeout |
| `WebhookSignatureException` | firma invalida (`reason()`: MALFORMED, EXPIRED, MISMATCH) |

```java
try { ... } catch (InsufficientBalanceException e) { System.out.println(e.topUp()); }
catch (VinocApiException e) { System.err.println(e.status() + " " + e.code() + " " + e.requestId()); }
```

## Novedades de 1.1: Clave, enlaces cortos, flujos, llamadas, enmascaramiento

Cada recurso de la especificación pública es una API generada en el cliente; la 1.1 agrega estas etiquetas:

| Recurso | Acceso |
|---|---|
| Omni Clave (verificación, OTP) | `clave()` (`verify` se conserva como alias) |
| Enlaces cortos | `shortLinks()` |
| Omni Velo (enmascaramiento de números) | `masking()` |
| Flujos (Cauce) | `flows()` |
| Llamadas | `calls()` |
| OAuth (registro de clientes, token, revocación) | `api(OAuthApi.class)` |

Cualquier clase generada también se alcanza por nombre con `client.api(...)`. Las listas
aceptan `limit` de 1 a 200 (por omisión 50; un valor mayor se limita a 200). Cero, negativos o valores no numéricos responden `400 invalid_limit`, que
se lanza como el error de petición inválida con `code == "invalid_limit"`. Continúa con `next_cursor` (los ayudantes de paginación lo hacen por ti).
Archivos ejecutables: los ejemplos `clave`, `short-link` y `events` en `examples/`.

```java
VerificationObject v = client.clave().verificationsCreate(ac, new VerificationCreate().to("+5215512345678").codeLength(6), null);
VerificationCheckResult r = client.clave().verificationCheck(ac, v.getId(), new VerificationCheckBody().code("123456")); // r.getValid()
ShortLink link = client.shortLinks().shortLinksCreate(ac, new CreateShortLinkBody().url("https://example.com/offer")); // link.getShortUrl()
```

## Espera de OTP (long-poll)

```java
String codigo = client.numbersWait().waitForCode(ac, "PN...", NumbersWait.Options.create().timeout(Duration.ofSeconds(120)));
JsonObject sms = client.numbersWait().waitForMessage(ac, "PN...", NumbersWait.Options.create().matchRegex("(?i)codigo"));
```

Repite `GET /companies/{ac}/numbers/{pn}/messages:wait` (hasta 25 s por peticion) hasta agotar el tiempo total y entonces lanza
`VinocTimeoutException`. Los mensajes que el filtro rechaza se omiten sin verse dos veces.

## Peticiones crudas

`client.raw().request("GET", "/ruta/nueva", RawRequest.create().query("limit", 5))` usa el mismo transporte (autenticacion,
reintentos, idempotencia, errores) y devuelve JSON decodificado.

## Regeneracion

El paquete `mx.vinoc.omni.generated` lo produce `make sdk-java`; no lo edites. Todo lo demas esta escrito a mano y no requiere
cambios cuando cambia la especificacion.

## Desarrollo

`sh sdks/scripts/sdks.sh test java` (solo con Docker) ejecuta las pruebas unitarias contra un servidor HTTP en proceso y compila los ejemplos.

Licencia: MIT.
