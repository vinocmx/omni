# Vinoc Omni para .NET

SDK oficial de .NET para la API de [Vinoc Omni](https://omni.vinoc.mx): envía SMS, compra números, consulta números
(lookup), verifica OTP y recibe webhooks firmados. Para .NET 8. Incluye reintentos, llaves de idempotencia, errores tipados y paginación.

[English](README.md)

## Instalación

```sh
dotnet add package Vinoc.Omni
```

## Inicio rápido

```csharp
using Vinoc.Omni;
using Vinoc.Omni.Generated.Model;

using var client = new VinocClient(new VinocClientOptions
{
    ApiKey = new("SKxxxxxxxxxxxx", "secreto-de-tu-llave"),
});

// Enviar un SMS. La Idempotency-Key se agrega sola y se reutiliza en cada reintento, así que nunca envía dos veces.
await client.Messages.MessagesSendAsync("AC123",
    new SendMessageBody(body: "Hola desde Vinoc Omni", to: "+5215512345678"));

// Buscar y comprar un número.
var disponibles = await client.Numbers.NumbersAvailableAsync("AC123", country: "MX", limit: 5);
await client.Numbers.NumbersPurchaseAsync("AC123", new PurchaseBody(e164: "+5215500000000"));

// Consultar un número (lookup).
var info = await client.Lookups.LookupsCompanyGetAsync("AC123", "+5215512345678");

// Verificar un webhook (cuerpo crudo, nunca un objeto re-serializado).
Webhook.Verify(secreto, cuerpoCrudo, request.Headers["X-Vinoc-Signature"]);
```

Hay versiones ejecutables en [`examples/`](examples); se compilan en cada corrida de pruebas.

## Autenticación

Exactamente una de estas:

* `ApiKey = new(sid, secret)`: HTTP Basic (`Authorization: Basic base64(sid:secret)`).
* `BearerToken = "..."`: `Authorization: Bearer <token>`.

Si no das ninguna, el cliente lee `VINOC_KEY_SID` y `VINOC_KEY_SECRET` del entorno, así que `new VinocClient()` funciona.
`VINOC_BASE_URL` cambia la URL base y `VINOC_COMPANY_ID` se expone como `client.CompanyId` (los métodos generados siguen recibiendo
la empresa, `ac`, de forma explícita). Las credenciales nunca se imprimen en `ToString()` ni en el logger de depuración.

## Configuración

| Opción | Valor por defecto | Notas |
|---|---|---|
| `BaseUrl` | `https://omni.vinoc.mx/api/v1` | se quita la diagonal final |
| `Timeout` | 30 s | por intento HTTP |
| `ConnectTimeout` | 10 s | solo con el handler que crea el SDK |
| `MaxRetries` | 3 | reintentos después del primer intento; 0 los desactiva |
| `MaxRetryDelay` | 30 s | tope de cada espera, incluido `Retry-After` |
| `AutoIdempotencyKey` | true | agrega una llave a cada POST que no la tenga |
| `UserAgentSuffix` | ninguno | `vinoc-omni-dotnet/1.4.0 MiApp/1.2` |
| `Logger` | ninguno | resúmenes de una línea, nunca encabezados ni cuerpos |
| `InnerHandler` | ninguno | proxy, certificados, pila propia |

Puedes pasar tu propio `HttpClient` (por ejemplo de `IHttpClientFactory`); el SDK nunca lo desecha y su `Timeout` también aplica:

```csharp
var client = new VinocClient(new VinocClientOptions { ApiKey = new(sid, secret) }, factory.CreateClient("vinoc"));
```

## Todas las operaciones, sin código extra

`client.Api<T>()` devuelve cualquier clase de API generada (`MessagesApi`, `NumbersApi`, `WhatsAppApi`, ...) conectada al mismo
transporte, por lo que al regenerar la especificación no hay que editar nada a mano. Hay propiedades para las etiquetas principales:
`Messages`, `Numbers`, `Lookups`, `Verify`, `Webhooks`, `Billing`, `Campaigns`, `Contacts`, `OptOuts`, `Companies`, `Conversations`.
Los métodos generados, síncronos y asíncronos, pasan por la misma tubería de reintentos y errores.

Para un endpoint más nuevo que el SDK usa el método crudo (misma autenticación, reintentos, idempotencia y errores; devuelve JSON decodificado):

```csharp
var body = await client.SendAsync(HttpMethod.Get, "/companies/AC123/cosas", new RawRequest
{
    Query = new Dictionary<string, object?> { ["limit"] = 10 },
});
```

## Reintentos

Se reintenta: HTTP 429, 500, 502, 503, 504, errores de conexión y timeouts. El 429 siempre se reintenta; los 5xx y errores de red solo
cuando la petición se puede repetir sin riesgo: GET/HEAD/PUT/DELETE/OPTIONS, o cualquier petición con `Idempotency-Key`. La espera es
`Retry-After` (segundos o fecha HTTP, con tope en `MaxRetryDelay`) o retroceso exponencial con jitter completo:
`random(0, min(MaxRetryDelay, 0.5 s * 2^intento))`. Al agotar los reintentos se lanza la última respuesta como error tipado.

## Idempotencia

Cada POST recibe una `Idempotency-Key` (UUID v4) si no mandas una, y la misma llave se envía en todos los intentos de una llamada.
Normalmente no pases nada. Para controlarla, da la tuya en el argumento opcional `idempotencyKey` del método generado (`Idempotency.NewKey()` crea una) o con
`RawRequest.IdempotencyKey`. Con `AutoIdempotencyKey = false` se desactiva. `VinocResponse.IdempotentReplayed` indica que la API
respondió desde su caché.

## Paginación

Los listados devuelven `{data, next_cursor}`. El auxiliar sirve para todos y es perezoso:

```csharp
await foreach (var m in Pagination.PaginateAsync<MessagePage, Message>(
    (cursor, ct) => client.Messages.MessagesListAsync("AC123", 100, cursor, ct), maxItems: 1000))
{
    Console.WriteLine(m.Id);
}

foreach (var n in Pagination.Paginate<ObjectPage, object>(cursor => client.Numbers.NumbersList("AC123", cursor: cursor))) { }
```

`Pagination.PagesAsync` entrega páginas completas y `client.PaginateAsync(ruta, query)` recorre cualquier listado como JSON crudo.
Se detiene cuando `next_cursor` viene vacío y nunca cicla con un cursor repetido.

## Errores

Todo error hereda de `VinocException`:

| Clase | Cuándo |
|---|---|
| `VinocApiException` | cualquier respuesta HTTP de error: `Status`, `Code`, `Message`, `Details`, `RequestId`, `RetryAfter`, `Headers` |
| `VinocIdempotencyException` | `idempotency_key_required`, `invalid_idempotency_key`, `idempotency_key_reuse`, `idempotency_in_progress` |
| `VinocInsufficientBalanceException` | `insufficient_balance` (`TopUp`) |
| `VinocValidationException` | 422 `validation_error` (`Fields`) |
| `VinocBadRequestException` / `VinocAuthenticationException` / `VinocPermissionException` / `VinocNotFoundException` / `VinocConflictException` / `VinocRateLimitException` / `VinocServerException` | 400 / 401 / 403 / 404 / 409 / 429 / 5xx |
| `VinocConnectionException`, `VinocTimeoutException` | la petición no se completó |
| `VinocWebhookSignatureException` | firma de webhook inválida (`Reason`: Malformed, Expired, Mismatch) |

```csharp
try { await client.Messages.MessagesSendAsync(ac, cuerpo); }
catch (VinocInsufficientBalanceException e) { Console.WriteLine(e.TopUp); }
catch (VinocValidationException e) { Console.WriteLine(e.Fields); }
catch (VinocApiException e) { Console.WriteLine($"{e.Status} {e.Code} {e.RequestId}"); }
```

## Novedades de 1.1: Clave, enlaces cortos, flujos, llamadas, enmascaramiento

Cada recurso de la especificación pública es una API generada en el cliente; la 1.1 agrega estas etiquetas:

| Recurso | Acceso |
|---|---|
| Omni Clave (verificación, OTP) | `Clave` (`Verify` se conserva como alias) |
| Enlaces cortos | `ShortLinks` |
| Omni Velo (enmascaramiento de números) | `Masking` |
| Flujos (Cauce) | `Flows` |
| Llamadas | `Calls` |
| OAuth (registro de clientes, token, revocación) | `Api<OAuthApi>()` |

Cualquier clase generada también se alcanza por nombre con `client.api(...)`. Las listas
aceptan `limit` de 1 a 200 (por omisión 50; un valor mayor se limita a 200). Cero, negativos o valores no numéricos responden `400 invalid_limit`, que
se lanza como el error de petición inválida con `code == "invalid_limit"`. Continúa con `next_cursor` (los ayudantes de paginación lo hacen por ti).
Archivos ejecutables: los ejemplos `clave`, `short-link` y `events` en `examples/`.

```csharp
var v = await client.Clave.VerificationsCreateAsync(ac, new VerificationCreate(to: "+5215512345678", codeLength: 6));
var r = await client.Clave.VerificationCheckAsync(ac, v.Id, new VerificationCheckBody(code: "123456")); // r.Valid
var link = await client.ShortLinks.ShortLinksCreateAsync(ac, new CreateShortLinkBody(url: "https://example.com/offer")); // link.ShortUrl
```

## Webhooks

```csharp
// API mínima de ASP.NET Core
app.MapPost("/hooks/vinoc", async (HttpRequest req) =>
{
    using var ms = new MemoryStream();
    await req.Body.CopyToAsync(ms);
    try
    {
        var evt = Webhook.ConstructEvent(secreto, ms.ToArray(), req.Headers["X-Vinoc-Signature"]);
        return Results.Ok();
    }
    catch (VinocWebhookSignatureException) { return Results.BadRequest(); }
});
```

`Verify` lanza excepción, `IsValid` devuelve un bool y `Sign` genera un encabezado para pruebas y simuladores locales. La tolerancia por
defecto es de 300 s. La comparación es de tiempo constante (`CryptographicOperations.FixedTimeEquals`) y acepta varias firmas `v1`
(rotación de secretos).

## Espera de OTP (long poll)

```csharp
var codigo = await client.NumbersWait.WaitForCodeAsync("AC123", "+5215500000000",
    new WaitCodeOptions { Timeout = TimeSpan.FromSeconds(90) }, cancellationToken);

var mensaje = await client.NumbersWait.WaitForMessageAsync("AC123", "+5215500000000",
    new WaitOptions { MatchPattern = new Regex("Vinoc") }, cancellationToken);
```

Cada petición pide al servidor esperar hasta 25 s y el auxiliar repite hasta cumplir el `Timeout` total (120 s por defecto); entonces
lanza `VinocTimeoutException`. Los mensajes que no coinciden se omiten sin verse dos veces.

## Regeneración

`src/Vinoc.Omni/Generated/` lo produce `make sdk-dotnet`; no lo edites. Todo lo demás está escrito a mano.

## Licencia

MIT
