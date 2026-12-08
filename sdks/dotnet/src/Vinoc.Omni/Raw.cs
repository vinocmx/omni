using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Vinoc.Omni;

/// <summary>Options of a raw request (<see cref="VinocClient.SendAsync(HttpMethod, string, RawRequest?, CancellationToken)"/>).</summary>
public sealed class RawRequest
{
    /// <summary>Query string parameters; <c>null</c> values are skipped, collections repeat the key.</summary>
    public IDictionary<string, object?>? Query { get; set; }

    /// <summary>JSON body (any object Newtonsoft can serialize, a <see cref="JToken"/>, or a pre-serialized JSON <see cref="string"/> wrapped in <see cref="JRaw"/>).</summary>
    public object? Body { get; set; }

    /// <summary>Extra request headers.</summary>
    public IDictionary<string, string>? Headers { get; set; }

    /// <summary>Idempotency-Key for this call (otherwise generated automatically for POSTs).</summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>Override of the per-attempt HTTP timeout for this call.</summary>
    public TimeSpan? Timeout { get; set; }
}

/// <summary>A successful raw answer.</summary>
public sealed class VinocResponse
{
    /// <summary>HTTP status.</summary>
    public HttpStatusCode Status { get; }
    /// <summary>Response headers (case-insensitive names).</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }
    /// <summary>Decoded JSON body, or <c>null</c> when the body was empty.</summary>
    public JToken? Body { get; }
    /// <summary>True when the API answered from the idempotency cache (<c>Idempotent-Replayed: true</c>).</summary>
    public bool IdempotentReplayed =>
        Headers.TryGetValue("Idempotent-Replayed", out var v) && string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);

    internal VinocResponse(HttpStatusCode status, IReadOnlyDictionary<string, string> headers, JToken? body)
    {
        Status = status;
        Headers = headers;
        Body = body;
    }
}

/// <summary>Forwards to an externally owned <see cref="HttpClient"/> (e.g. one from <c>IHttpClientFactory</c>) without disposing it.</summary>
internal sealed class HttpClientForwarder : HttpMessageHandler
{
    private readonly HttpClient _client;

    public HttpClientForwarder(HttpClient client) => _client = client;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        _client.SendAsync(request, cancellationToken);
}
