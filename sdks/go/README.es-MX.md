# SDK de Vinoc Omni para Go

SDK oficial de Go para la API de [Vinoc Omni](https://omni.vinoc.mx): SMS, números, consultas (lookups), verificación y webhooks.
Combina un **cliente tipado generado** para todas las operaciones (`generated/`) con una capa pequeña escrita a mano:
autenticación, reintentos, llaves de idempotencia automáticas, errores tipados, paginación, verificación de webhooks y un
ayudante de long-poll para códigos OTP.

Requiere Go 1.23 o superior. Además de la biblioteca estándar solo depende de `gopkg.in/validator.v2` (lo usa el código generado).

## Instalación

```sh
go get github.com/vinocmx/omni/sdks/go@v1.3.0
```

Este módulo vive en el subdirectorio `sdks/go` del repositorio, por eso sus tags de versión son `sdks/go/vX.Y.Z`
(por ejemplo `sdks/go/v1.3.0`); `go get ...@v1.3.0` los resuelve por ti.

```go
import (
    omni "github.com/vinocmx/omni/sdks/go"
    "github.com/vinocmx/omni/sdks/go/generated"
)
```

## Inicio rápido

```go
ctx := context.Background()

// Credenciales desde VINOC_KEY_SID / VINOC_KEY_SECRET, empresa desde VINOC_COMPANY_ID.
client, err := omni.NewClient()
if err != nil { log.Fatal(err) }
ac := client.CompanyID

// Enviar un SMS. El SDK agrega una Idempotency-Key (estable entre reintentos); .IdempotencyKey(k) la reemplaza.
body := generated.NewSendMessageBody("Tu código es 123456", "+5215522222222")
resp, err := client.API.MessagesAPI.MessagesSend(ctx, ac).
    SendMessageBody(*body).Execute()
if err = omni.Check(resp, err); err != nil { log.Fatal(err) }

// Comprar un número.
avail, err := omni.Result(client.API.NumbersAPI.NumbersAvailable(ctx, ac).Country("MX").Limit(5).Execute())
if err != nil { log.Fatal(err) }
bought, err := omni.Result(client.API.NumbersAPI.NumbersPurchase(ctx, ac).
    PurchaseBody(*generated.NewPurchaseBody(avail.Data[0].E164)).Execute())

// Lookup.
res, err := omni.Result(client.API.LookupsAPI.LookupsGet(ctx, "+5215522222222").Execute())

// Verificar un webhook (¡cuerpo crudo!).
event, err := omni.ConstructEvent(secret, rawBody, r.Header.Get(omni.SignatureHeader))
```

Todas las operaciones de la especificación están en `client.API.<Tag>API.<Operación>(...)`: cuando la especificación crece y
se regenera el SDK, las operaciones nuevas aparecen sin escribir código a mano. Hay programas completos en [`examples/`](examples).

## Autenticación

```go
omni.NewClient(omni.WithAPIKey("SK...", "secret"))   // HTTP Basic
omni.NewClient(omni.WithBearerToken("token"))         // Bearer
omni.NewClient()                                      // VINOC_KEY_SID + VINOC_KEY_SECRET
```

Usa una llave o un token, nunca ambos. Las credenciales solo se envían al host de la URL base configurada (nunca a un destino
de redirección) y no aparecen al imprimir el cliente o sus opciones, ni en errores ni en logs.

## Configuración

| Opción | Valor por defecto | Variable de entorno |
|---|---|---|
| `WithBaseURL(u)` | `https://omni.vinoc.mx/api/v1` | `VINOC_BASE_URL` |
| `WithCompanyID(id)` -> `client.CompanyID` | | `VINOC_COMPANY_ID` |
| `WithTimeout(d)` por intento HTTP | 30 s | |
| `WithConnectTimeout(d)` | 10 s | |
| `WithMaxRetries(n)` (0 desactiva) | 3 | |
| `WithMaxRetryDelay(d)` | 30 s | |
| `WithAutoIdempotencyKey(bool)` | true | |
| `WithUserAgentSuffix("MiApp/1.2")` | `vinoc-omni-go/1.3.0 MiApp/1.2` | |
| `WithHTTPClient(hc)` (proxy, TLS, trazas por debajo) | | |
| `WithLogger(*slog.Logger)` logs de depuración sin secretos, encabezados ni cuerpos | apagado | |

## Reintentos

Viven en el `http.RoundTripper` bajo el cliente generado, así que todas las llamadas se benefician. Se reintenta ante 429, 500,
502, 503, 504 y errores de red o timeouts. El 429 siempre se reintenta; los 5xx y errores de red solo cuando repetir la
petición es seguro (GET/HEAD/PUT/DELETE/OPTIONS, o cualquier petición con `Idempotency-Key`). La espera es `Retry-After`
(segundos o fecha HTTP, limitada al máximo) o retroceso exponencial con jitter completo. En todos los intentos se envía la
misma `Idempotency-Key`.

## Idempotencia

Todo POST (llamadas generadas y `Do`/`Raw`) recibe una `Idempotency-Key` UUID v4
automática, salvo que envíes una: `RawOptions.IdempotencyKey`, `omni.WithIdempotencyKey(ctx, key)` o el `.IdempotencyKey(key)`
del builder generado. `omni.IsReplayed(resp)` indica si la respuesta fue una repetición (`Idempotent-Replayed: true`).

## Paginación

```go
// Cualquier listado generado que responda *generated.ObjectPage:
for item, err := range omni.PaginateObjects(ctx, func(ctx context.Context, cursor string) (*generated.ObjectPage, *http.Response, error) {
    req := client.API.NumbersAPI.NumbersList(ctx, ac).Limit(50)
    if cursor != "" { req = req.Cursor(cursor) }
    return req.Execute()
}, omni.WithMaxItems(500)) {
    if err != nil { return err }
    fmt.Println(item)
}

// Totalmente genérico: omni.Paginate / omni.Pages con tu propia función, o client.PaginateRaw(ctx, ruta, query).
```

La iteración es perezosa, termina cuando `next_cursor` viene vacío, nunca entra en ciclo con un cursor repetido y admite
`WithMaxItems`.

## Errores

Las llamadas generadas reportan las respuestas no 2xx como `*generated.GenericOpenAPIError`; conviértelas con
`omni.AsError(err, resp)` o envuelve la llamada con `omni.Result(...)` / `omni.Check(...)`. `Do`/`Raw` devuelven errores tipados
directamente.

```go
_, err := omni.Result(client.API.NumbersAPI.NumbersList(ctx, ac).Execute())

var rl *omni.RateLimitError
var bal *omni.InsufficientBalanceError
var api *omni.APIError // coincide con todos los errores HTTP de abajo
switch {
case errors.As(err, &rl):  time.Sleep(rl.RetryAfter)
case errors.As(err, &bal): fmt.Println("recarga:", bal.TopUp)
case errors.As(err, &api): fmt.Println(api.Status, api.Code, api.RequestID)
}
```

`IdempotencyError`, `InsufficientBalanceError`, `ValidationError` (`Fields`), `BadRequestError`, `AuthenticationError`,
`PermissionError`, `NotFoundError`, `ConflictError`, `RateLimitError` y `ServerError` incluyen `*APIError` (`Status`, `Code`,
`Message`, `Details`, `RequestID`, `RetryAfter`, `Headers`). `ConnectionError`, `TimeoutError` y `WebhookSignatureError`
cubren el resto; `errors.Is(err, omni.ErrVinoc)` identifica cualquier error del SDK.

## Novedades de 1.1: Clave, enlaces cortos, flujos, llamadas, enmascaramiento

Cada recurso de la especificación pública es una API generada en el cliente; la 1.1 agrega estas etiquetas:

| Recurso | Acceso |
|---|---|
| Omni Clave (verificación, OTP) | `API.OmniClaveAPI` |
| Enlaces cortos | `API.ShortLinksAPI` |
| Omni Velo (enmascaramiento de números) | `API.OmniVeloAPI` |
| Flujos (Cauce) | `API.FlowsAPI` |
| Llamadas | `API.CallsAPI` |
| OAuth (registro de clientes, token, revocación) | `API.OAuthAPI` |

Cualquier clase generada también se alcanza por nombre con `client.api(...)`. Las listas
aceptan `limit` de 1 a 200 (por omisión 50; un valor mayor se limita a 200). Cero, negativos o valores no numéricos responden `400 invalid_limit`, que
se lanza como el error de petición inválida con `code == "invalid_limit"`. Continúa con `next_cursor` (los ayudantes de paginación lo hacen por ti).
Archivos ejecutables: los ejemplos `clave`, `short-link` y `events` en `examples/`.

```go
v, err := omni.Result(client.API.OmniClaveAPI.VerificationsCreate(ctx, ac).VerificationCreate(*generated.NewVerificationCreate("+5215512345678")).Execute())
res, err := omni.Result(client.API.OmniClaveAPI.VerificationCheck(ctx, ac, v.Id).VerificationCheckBody(*generated.NewVerificationCheckBody("123456")).Execute()) // res.Valid
link, err := omni.Result(client.API.ShortLinksAPI.ShortLinksCreate(ctx, ac).CreateShortLinkBody(*generated.NewCreateShortLinkBody("https://example.com/offer")).Execute()) // link.ShortUrl
```

## Webhooks

```go
event, err := omni.ConstructEvent(secret, rawBody, r.Header.Get(omni.SignatureHeader)) // verifica y decodifica
err = omni.VerifyWebhook(secret, rawBody, header, omni.WebhookTolerance(2*time.Minute))
ok := omni.IsValidWebhook(secret, rawBody, header)
header := omni.SignWebhook(secret, rawBody, time.Now()) // pruebas / simuladores locales
```

Pasa siempre los bytes **crudos** del cuerpo. Encabezado `X-Vinoc-Signature: t=<unix>,v1=<hex>`; cualquier `v1` puede
coincidir (rotación de secretos); tolerancia por defecto de 300 s. Los fallos son `*omni.WebhookSignatureError` con `Reason`
`malformed`, `expired` o `mismatch`.

## Espera de códigos OTP (long poll)

```go
code, err := client.WaitForCode(ctx, ac, "+5215511111111", omni.WaitTimeout(90*time.Second))
msg, err := client.WaitForMessage(ctx, ac, pn, omni.WaitMatchBody(regexp.MustCompile(`Acme`)), omni.WaitSince(lastID))
```

Usa `GET /companies/{ac}/numbers/{pn}/messages:wait` en ciclo hasta el timeout total (120 s por defecto; cada petición espera
como máximo 25 s). Los mensajes que no coinciden se omiten sin verse dos veces. Al agotarse el tiempo el error es
`*omni.TimeoutError`.

## Peticiones crudas

`client.Do(ctx, "POST", "/ruta", &omni.RawOptions{Body: ...}, &out)` y `client.Raw(...)` pasan por el mismo transporte
(autenticación, reintentos, idempotencia, errores tipados): úsalas para endpoints más nuevos que este SDK.

## Regeneración

`generated/` lo produce `make sdk-go` a partir de `openapi/omni-public.json`; no lo edites. El código escrito a mano vive en
la raíz del módulo. Pruebas: `sh sdks/scripts/sdks.sh test go` (corre en Docker).
