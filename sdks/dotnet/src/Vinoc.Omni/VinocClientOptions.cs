using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Vinoc.Omni;

/// <summary>HTTP Basic credentials: an API key id (<c>SK...</c>) and its secret.</summary>
/// <param name="Sid">The key id.</param>
/// <param name="Secret">The key secret.</param>
public sealed record VinocApiKey(string Sid, string Secret)
{
    /// <summary>Never prints credentials.</summary>
    public override string ToString() => "VinocApiKey(***)";
}

/// <summary>Client configuration. Set exactly one of <see cref="ApiKey"/> / <see cref="BearerToken"/>, or neither to use the environment.</summary>
public sealed class VinocClientOptions
{
    /// <summary>Default API base URL (the spec's first server).</summary>
    public const string DefaultBaseUrl = "https://omni.vinoc.mx/api/v1";

    /// <summary>HTTP Basic credentials. Environment fallback: <c>VINOC_KEY_SID</c> + <c>VINOC_KEY_SECRET</c>.</summary>
    public VinocApiKey? ApiKey { get; set; }

    /// <summary>Bearer token credentials (alternative to <see cref="ApiKey"/>).</summary>
    public string? BearerToken { get; set; }

    /// <summary>Base URL; default <c>VINOC_BASE_URL</c> or <see cref="DefaultBaseUrl"/>. A trailing slash is trimmed.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Company id (<c>AC...</c>) exposed as <c>client.CompanyId</c>; default <c>VINOC_COMPANY_ID</c>.</summary>
    public string? CompanyId { get; set; }

    /// <summary>Timeout of each HTTP attempt (default 30 s).</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>TCP connect timeout (default 10 s; only applies to the handler the SDK creates).</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Retries after the first attempt (default 3; 0 disables retrying).</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>Upper bound of any single retry delay, including <c>Retry-After</c> (default 30 s).</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Add an <c>Idempotency-Key</c> to every POST that has none (default true).</summary>
    public bool AutoIdempotencyKey { get; set; } = true;

    /// <summary>Appended to the User-Agent: <c>vinoc-omni-dotnet/&lt;version&gt; MyApp/1.2</c>.</summary>
    public string? UserAgentSuffix { get; set; }

    /// <summary>Optional debug hook. Receives one-line request summaries; never headers, credentials or bodies.</summary>
    public Action<string>? Logger { get; set; }

    /// <summary>Custom handler under the SDK pipeline (proxy, certificates, tests). Owned and disposed by the client.</summary>
    public HttpMessageHandler? InnerHandler { get; set; }

    /// <summary>Random source in [0,1) for backoff jitter. Injectable so tests run instantly.</summary>
    public Func<double>? Jitter { get; set; }

    /// <summary>Sleep function used between retries. Injectable so tests run instantly.</summary>
    public Func<TimeSpan, CancellationToken, Task>? Sleep { get; set; }

    /// <summary>Environment lookup (default <see cref="Environment.GetEnvironmentVariable(string)"/>). Injectable for tests.</summary>
    public Func<string, string?>? Environment { get; set; }

    /// <summary>Never prints credentials.</summary>
    public override string ToString() =>
        "VinocClientOptions { ApiKey = " + (ApiKey == null ? "null" : "***") +
        ", BearerToken = " + (BearerToken == null ? "null" : "***") +
        ", BaseUrl = " + (BaseUrl ?? "(default)") + ", MaxRetries = " + MaxRetries + " }";
}
