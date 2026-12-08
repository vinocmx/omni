using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vinoc.Omni.Generated.Api;
using GeneratedConfiguration = Vinoc.Omni.Generated.Client.Configuration;

namespace Vinoc.Omni;

/// <summary>
/// Entry point of the SDK. Every generated <c>*Api</c> class is reachable through <see cref="Api{T}"/> (and the convenience properties
/// for the main tags), all of them sharing one transport: authentication, retries, idempotency keys and typed errors.
/// </summary>
public sealed class VinocClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly GeneratedConfiguration _config;
    private readonly ConcurrentDictionary<Type, object> _apis = new();
    private readonly Lazy<NumbersWait> _wait;
    private bool _disposed;

    /// <summary>The effective API base URL (no trailing slash).</summary>
    public string BaseUrl { get; }

    /// <summary>The company id from the options or <c>VINOC_COMPANY_ID</c> (generated methods still take it explicitly as <c>ac</c>).</summary>
    public string? CompanyId { get; }

    /// <summary>The User-Agent this client sends.</summary>
    public string UserAgent { get; }

    /// <summary>Creates a client that owns its HTTP stack. With no options, everything comes from the environment.</summary>
    public VinocClient(VinocClientOptions? options = null) : this(options, null) { }

    /// <summary>
    /// Creates a client on top of an externally owned <see cref="HttpClient"/> (for example <c>IHttpClientFactory.CreateClient("vinoc")</c>).
    /// The SDK pipeline (auth, retries, errors) runs in front of it and the client is never disposed by us. Its own <c>Timeout</c> still applies.
    /// </summary>
    public VinocClient(VinocClientOptions? options, HttpClient? httpClient)
    {
        options ??= new VinocClientOptions();
        var env = options.Environment ?? Environment.GetEnvironmentVariable;

        string authorization;
        if (options.ApiKey != null && options.BearerToken != null)
            throw new ArgumentException("Set either ApiKey or BearerToken, not both.", nameof(options));
        if (options.ApiKey != null)
            authorization = BasicHeader(options.ApiKey.Sid, options.ApiKey.Secret);
        else if (!string.IsNullOrEmpty(options.BearerToken))
            authorization = "Bearer " + options.BearerToken;
        else
        {
            var sid = env("VINOC_KEY_SID");
            var secret = env("VINOC_KEY_SECRET");
            if (string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(secret))
                throw new ArgumentException("No credentials: set ApiKey or BearerToken, or the VINOC_KEY_SID and VINOC_KEY_SECRET environment variables.", nameof(options));
            authorization = BasicHeader(sid, secret);
        }

        var baseUrl = options.BaseUrl;
        if (string.IsNullOrEmpty(baseUrl)) baseUrl = env("VINOC_BASE_URL");
        if (string.IsNullOrEmpty(baseUrl)) baseUrl = VinocClientOptions.DefaultBaseUrl;
        BaseUrl = baseUrl.TrimEnd('/');
        CompanyId = string.IsNullOrEmpty(options.CompanyId) ? env("VINOC_COMPANY_ID") : options.CompanyId;

        UserAgent = SdkVersion.UserAgent + (string.IsNullOrWhiteSpace(options.UserAgentSuffix) ? string.Empty : " " + options.UserAgentSuffix!.Trim());

        HttpMessageHandler inner;
        if (httpClient != null)
        {
            inner = new HttpClientForwarder(httpClient);
        }
        else
        {
            inner = options.InnerHandler ?? new SocketsHttpHandler { ConnectTimeout = options.ConnectTimeout };
        }
        var pipeline = new RetryHandler(authorization, options, UserAgent) { InnerHandler = inner };
        _http = new HttpClient(pipeline, disposeHandler: true) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

        // The generated ApiClient must not run its own timeout or auth: the handler owns both.
        _config = new GeneratedConfiguration { BasePath = BaseUrl, UserAgent = UserAgent, Timeout = TimeSpan.Zero };
        _wait = new Lazy<NumbersWait>(() => new NumbersWait(this));
    }

    private static string BasicHeader(string sid, string secret)
    {
        if (string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(secret))
            throw new ArgumentException("ApiKey needs a non-empty Sid and Secret.");
        return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(sid + ":" + secret));
    }

    /// <summary>
    /// A generated API class (<c>MessagesApi</c>, <c>NumbersApi</c>, ...) wired to this client's transport. One instance per type is cached.
    /// Works for every present and future generated tag with no hand-written code.
    /// </summary>
    public T Api<T>() where T : class
    {
        ThrowIfDisposed();
        return (T)_apis.GetOrAdd(typeof(T), static (type, self) =>
        {
            var ctor = type.GetConstructor(new[] { typeof(HttpClient), typeof(GeneratedConfiguration), typeof(HttpClientHandler) })
                ?? throw new InvalidOperationException(type.FullName + " is not a generated API class (no (HttpClient, Configuration, HttpClientHandler) constructor).");
            return ctor.Invoke(new object?[] { self._http, self._config, null });
        }, this);
    }

    /// <summary>Messages (send and read SMS).</summary>
    public MessagesApi Messages => Api<MessagesApi>();
    /// <summary>Numbers (search, buy, release, port).</summary>
    public NumbersApi Numbers => Api<NumbersApi>();
    /// <summary>Number lookups.</summary>
    public LookupsApi Lookups => Api<LookupsApi>();
    /// <summary>Omni Clave: verification (OTP), settings, templates and stats.</summary>
    public OmniClaveApi Clave => Api<OmniClaveApi>();
    /// <summary>Alias of <see cref="Clave"/> (the tag was called Verify before 1.1).</summary>
    public OmniClaveApi Verify => Clave;
    /// <summary>Omni Velo: number masking (services, numbers, sessions, interactions).</summary>
    public OmniVeloApi Masking => Api<OmniVeloApi>();
    /// <summary>Calls (place, list, hang up).</summary>
    public CallsApi Calls => Api<CallsApi>();
    /// <summary>Flows (Cauce): create, validate, publish, revisions.</summary>
    public FlowsApi Flows => Api<FlowsApi>();
    /// <summary>Short links.</summary>
    public ShortLinksApi ShortLinks => Api<ShortLinksApi>();
    /// <summary>Webhook configuration and deliveries.</summary>
    public WebhooksApi Webhooks => Api<WebhooksApi>();
    /// <summary>Billing and balance.</summary>
    public BillingApi Billing => Api<BillingApi>();
    /// <summary>Campaigns.</summary>
    public CampaignsApi Campaigns => Api<CampaignsApi>();
    /// <summary>Contacts.</summary>
    public ContactsApi Contacts => Api<ContactsApi>();
    /// <summary>Opt-outs.</summary>
    public OptOutsApi OptOuts => Api<OptOutsApi>();
    /// <summary>Companies.</summary>
    public CompaniesApi Companies => Api<CompaniesApi>();
    /// <summary>Conversations.</summary>
    public ConversationsApi Conversations => Api<ConversationsApi>();

    /// <summary>Long-poll helpers for inbound messages and OTP codes.</summary>
    public NumbersWait NumbersWait => _wait.Value;

    /// <summary>
    /// A raw request through the same transport (auth, retries, idempotency, user-agent, error mapping): the escape hatch for endpoints
    /// newer than the SDK. <paramref name="path"/> is relative to the base URL and starts with <c>/</c>. Returns the decoded JSON body.
    /// </summary>
    public async Task<JToken?> SendAsync(HttpMethod method, string path, RawRequest? request = null, CancellationToken cancellationToken = default)
        => (await SendWithResponseAsync(method, path, request, cancellationToken).ConfigureAwait(false)).Body;

    /// <summary>Same as <see cref="SendAsync(HttpMethod, string, RawRequest?, CancellationToken)"/> but returns status and headers too (e.g. <c>Idempotent-Replayed</c>).</summary>
    public async Task<VinocResponse> SendWithResponseAsync(HttpMethod method, string path, RawRequest? request = null, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (method == null) throw new ArgumentNullException(nameof(method));
        if (string.IsNullOrEmpty(path)) throw new ArgumentException("path is required", nameof(path));
        request ??= new RawRequest();

        using var msg = new HttpRequestMessage(method, BuildUri(path, request.Query));
        msg.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (request.Headers != null)
            foreach (var h in request.Headers) msg.Headers.TryAddWithoutValidation(h.Key, h.Value);
        if (request.IdempotencyKey != null)
        {
            msg.Headers.Remove(Idempotency.Header);
            msg.Headers.TryAddWithoutValidation(Idempotency.Header, request.IdempotencyKey);
        }
        if (request.Body != null)
        {
            var json = request.Body is JToken tok ? tok.ToString(Formatting.None) : JsonConvert.SerializeObject(request.Body);
            msg.Content = new StringContent(json, new UTF8Encoding(false), "application/json");
        }
        if (request.Timeout is { } t) msg.Options.Set(RetryHandler.TimeoutKey, t);

        using var response = await _http.SendAsync(msg, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in response.Headers) headers[kv.Key] = string.Join(", ", kv.Value);
        foreach (var kv in response.Content.Headers) headers[kv.Key] = string.Join(", ", kv.Value);
        JToken? body = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            try { body = JToken.Parse(text); }
            catch (JsonException ex) { throw new VinocException("The API answered " + (int)response.StatusCode + " with a body that is not JSON.", ex); }
        }
        return new VinocResponse(response.StatusCode, headers, body);
    }

    /// <summary>
    /// Lazily iterates every item of a list endpoint called through <see cref="SendAsync(HttpMethod, string, RawRequest?, CancellationToken)"/>
    /// (<c>{data, next_cursor}</c> pages, <c>?cursor=</c> follow-ups).
    /// </summary>
    public IAsyncEnumerable<JToken> PaginateAsync(string path, IDictionary<string, object?>? query = null, int? maxItems = null, CancellationToken cancellationToken = default) =>
        Pagination.PaginateAsync<JObject, JToken>(
            async (cursor, ct) =>
            {
                var q = query == null ? new Dictionary<string, object?>() : new Dictionary<string, object?>(query);
                if (cursor != null) q["cursor"] = cursor;
                var body = await SendAsync(HttpMethod.Get, path, new RawRequest { Query = q }, ct).ConfigureAwait(false);
                return body as JObject ?? new JObject();
            },
            page => page["data"] as JArray ?? (IEnumerable<JToken>)Array.Empty<JToken>(),
            page => page["next_cursor"]?.Type == JTokenType.String ? (string?)page["next_cursor"] : null,
            maxItems, cancellationToken);

    private string BuildUri(string path, IDictionary<string, object?>? query)
    {
        var sb = new StringBuilder(BaseUrl);
        if (path[0] != '/') sb.Append('/');
        sb.Append(path);
        var first = path.IndexOf('?') < 0;
        if (query != null)
        {
            foreach (var kv in query)
            {
                if (kv.Value == null) continue;
                var values = kv.Value is IEnumerable e && kv.Value is not string ? e : new[] { kv.Value };
                foreach (var v in values)
                {
                    if (v == null) continue;
                    sb.Append(first ? '?' : '&');
                    first = false;
                    sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(QueryValue(v)));
                }
            }
        }
        return sb.ToString();
    }

    private static string QueryValue(object v) => v switch
    {
        bool b => b ? "true" : "false",
        DateTime dt => dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? string.Empty,
    };

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(VinocClient));
    }

    /// <summary>Releases the HTTP stack the client owns (an external <see cref="HttpClient"/> is left alone).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var api in _apis.Values)
            if (api is IDisposable d) d.Dispose();
        _apis.Clear();
        _http.Dispose();
    }

    /// <summary>Never prints credentials.</summary>
    public override string ToString() => "VinocClient { BaseUrl = " + BaseUrl + ", Auth = *** }";
}
