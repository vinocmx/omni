using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace Vinoc.Omni;

/// <summary>Base class of every failure raised by the SDK.</summary>
public class VinocException : Exception
{
    /// <summary>Creates the exception.</summary>
    public VinocException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>The request never produced an HTTP answer (DNS, TCP, TLS...).</summary>
public class VinocConnectionException : VinocException
{
    /// <summary>Creates the exception.</summary>
    public VinocConnectionException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>The request timed out (client side).</summary>
public class VinocTimeoutException : VinocException
{
    /// <summary>Creates the exception.</summary>
    public VinocTimeoutException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Why a webhook signature was rejected.</summary>
public enum WebhookFailure
{
    /// <summary>The signature header could not be parsed.</summary>
    Malformed,
    /// <summary>The signed timestamp is outside the tolerance window.</summary>
    Expired,
    /// <summary>No signature matches the secret and body.</summary>
    Mismatch,
}

/// <summary>A webhook signature did not verify.</summary>
public class VinocWebhookSignatureException : VinocException
{
    /// <summary>Why it failed.</summary>
    public WebhookFailure Reason { get; }

    /// <summary>Creates the exception.</summary>
    public VinocWebhookSignatureException(WebhookFailure reason, string message) : base(message) => Reason = reason;
}

/// <summary>An HTTP error answer from the API (<c>{"error": {"code", "message", "details"?}}</c>).</summary>
public class VinocApiException : VinocException
{
    /// <summary>HTTP status code.</summary>
    public int Status { get; }
    /// <summary>Stable error code (<c>http_&lt;status&gt;</c> when the body is not the envelope).</summary>
    public string Code { get; }
    /// <summary>The <c>error.details</c> object, when present.</summary>
    public JToken? Details { get; }
    /// <summary>Value of the <c>X-Request-Id</c> response header.</summary>
    public string? RequestId { get; }
    /// <summary>Seconds from the <c>Retry-After</c> header (HTTP-date forms are converted), when present.</summary>
    public double? RetryAfter { get; }
    /// <summary>Response headers (names compare case-insensitively). Request headers are never kept.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>Creates the exception.</summary>
    public VinocApiException(int status, string code, string message, JToken? details,
        string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(message)
    {
        Status = status;
        Code = code;
        Details = details;
        RequestId = requestId;
        RetryAfter = retryAfter;
        Headers = headers;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var s = GetType().Name + ": [" + Status.ToString(CultureInfo.InvariantCulture) + " " + Code + "] " + Message;
        return RequestId == null ? s : s + " (request_id=" + RequestId + ")";
    }

    private static readonly string[] IdempotencyCodes =
    {
        "idempotency_key_required", "invalid_idempotency_key", "idempotency_key_reuse", "idempotency_in_progress",
    };

    /// <summary>
    /// Maps an HTTP answer to the right subclass: <c>error.code</c> first (idempotency_*, insufficient_balance), then the status.
    /// </summary>
    public static VinocApiException FromResponse(int status, string? body, IReadOnlyDictionary<string, string> headers, double? retryAfter = null)
    {
        string? code = null;
        string? message = null;
        JToken? details = null;
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                if (JToken.Parse(body) is JObject root && root["error"] is JObject err)
                {
                    code = err["code"]?.Type == JTokenType.String ? (string?)err["code"] : null;
                    message = err["message"]?.Type == JTokenType.String ? (string?)err["message"] : null;
                    var d = err["details"];
                    details = d == null || d.Type == JTokenType.Null ? null : d;
                }
            }
            catch (Newtonsoft.Json.JsonException) { /* not JSON: treated as a non-envelope body */ }
        }

        if (code == null)
        {
            code = "http_" + status.ToString(CultureInfo.InvariantCulture);
            var text = (body ?? string.Empty).Trim();
            if (text.Length > 200) text = text.Substring(0, 200);
            message = text.Length > 0 ? text : "HTTP " + status.ToString(CultureInfo.InvariantCulture);
        }
        message ??= code;

        headers.TryGetValue("X-Request-Id", out var requestId);

        if (Array.IndexOf(IdempotencyCodes, code) >= 0)
            return new VinocIdempotencyException(status, code, message, details, requestId, retryAfter, headers);
        if (code == "insufficient_balance")
            return new VinocInsufficientBalanceException(status, code, message, details, requestId, retryAfter, headers);
        if (status == 422 && code == "validation_error")
            return new VinocValidationException(status, code, message, details, requestId, retryAfter, headers);
        return status switch
        {
            400 => new VinocBadRequestException(status, code, message, details, requestId, retryAfter, headers),
            401 => new VinocAuthenticationException(status, code, message, details, requestId, retryAfter, headers),
            403 => new VinocPermissionException(status, code, message, details, requestId, retryAfter, headers),
            404 => new VinocNotFoundException(status, code, message, details, requestId, retryAfter, headers),
            409 => new VinocConflictException(status, code, message, details, requestId, retryAfter, headers),
            429 => new VinocRateLimitException(status, code, message, details, requestId, retryAfter, headers),
            >= 500 => new VinocServerException(status, code, message, details, requestId, retryAfter, headers),
            _ => new VinocApiException(status, code, message, details, requestId, retryAfter, headers),
        };
    }
}

/// <summary>Idempotency-Key missing, malformed, reused with a different body or still in progress.</summary>
public class VinocIdempotencyException : VinocApiException
{
    /// <inheritdoc />
    public VinocIdempotencyException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }
}

/// <summary>Not enough balance (<c>insufficient_balance</c>).</summary>
public class VinocInsufficientBalanceException : VinocApiException
{
    /// <inheritdoc />
    public VinocInsufficientBalanceException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }

    /// <summary><c>details.top_up</c>: the suggested top-up (currency, suggested_minor).</summary>
    public JToken? TopUp => Details?["top_up"];
}

/// <summary>422 <c>validation_error</c>.</summary>
public class VinocValidationException : VinocApiException
{
    /// <inheritdoc />
    public VinocValidationException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }

    /// <summary><c>details.fields</c>: field name to reason.</summary>
    public JObject? Fields => Details?["fields"] as JObject;
}

/// <summary>400 (other than idempotency codes).</summary>
public class VinocBadRequestException : VinocApiException
{
    /// <inheritdoc />
    public VinocBadRequestException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }
}

/// <summary>401.</summary>
public class VinocAuthenticationException : VinocApiException
{
    /// <inheritdoc />
    public VinocAuthenticationException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }
}

/// <summary>403.</summary>
public class VinocPermissionException : VinocApiException
{
    /// <inheritdoc />
    public VinocPermissionException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }
}

/// <summary>404.</summary>
public class VinocNotFoundException : VinocApiException
{
    /// <inheritdoc />
    public VinocNotFoundException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }
}

/// <summary>409 (other than idempotency codes).</summary>
public class VinocConflictException : VinocApiException
{
    /// <inheritdoc />
    public VinocConflictException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }
}

/// <summary>429.</summary>
public class VinocRateLimitException : VinocApiException
{
    /// <inheritdoc />
    public VinocRateLimitException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }
}

/// <summary>5xx.</summary>
public class VinocServerException : VinocApiException
{
    /// <inheritdoc />
    public VinocServerException(int status, string code, string message, JToken? details, string? requestId, double? retryAfter, IReadOnlyDictionary<string, string> headers)
        : base(status, code, message, details, requestId, retryAfter, headers) { }
}
