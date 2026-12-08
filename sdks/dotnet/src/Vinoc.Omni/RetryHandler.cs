using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Vinoc.Omni;

/// <summary>
/// The transport shared by every call (generated <c>*Api</c> classes and <see cref="VinocClient.SendAsync(HttpMethod, string, RawRequest?, CancellationToken)"/>):
/// authentication, User-Agent, automatic Idempotency-Key, retries with <c>Retry-After</c> / exponential backoff with full jitter,
/// and typed errors (non-2xx answers are thrown as <see cref="VinocApiException"/> from <c>SendAsync</c>).
/// </summary>
public sealed class RetryHandler : DelegatingHandler
{
    /// <summary>Per-request override of the attempt timeout (long polls need more than the default).</summary>
    public static readonly HttpRequestOptionsKey<TimeSpan> TimeoutKey = new("Vinoc.Timeout");

    private readonly string _authorization;
    private readonly string _userAgent;
    private readonly int _maxRetries;
    private readonly TimeSpan _maxRetryDelay;
    private readonly TimeSpan _timeout;
    private readonly bool _autoKey;
    private readonly Action<string>? _logger;
    private readonly Func<double> _jitter;
    private readonly Func<TimeSpan, CancellationToken, Task> _sleep;

    /// <summary>Creates the handler. Normally built by <see cref="VinocClient"/>; public so it can be added to an <c>IHttpClientFactory</c> pipeline.</summary>
    /// <param name="authorizationHeader">Full <c>Authorization</c> header value.</param>
    /// <param name="options">Retry and timeout settings.</param>
    /// <param name="userAgent">User-Agent value.</param>
    public RetryHandler(string authorizationHeader, VinocClientOptions options, string? userAgent = null)
    {
        _authorization = authorizationHeader ?? throw new ArgumentNullException(nameof(authorizationHeader));
        if (options == null) throw new ArgumentNullException(nameof(options));
        _userAgent = userAgent ?? SdkVersion.UserAgent;
        _maxRetries = Math.Max(0, options.MaxRetries);
        _maxRetryDelay = options.MaxRetryDelay < TimeSpan.Zero ? TimeSpan.Zero : options.MaxRetryDelay;
        _timeout = options.Timeout;
        _autoKey = options.AutoIdempotencyKey;
        _logger = options.Logger;
        _jitter = options.Jitter ?? Random.Shared.NextDouble;
        _sleep = options.Sleep ?? ((d, ct) => Task.Delay(d, ct));
    }

    private static bool IsRetryableStatus(HttpStatusCode s) =>
        s == HttpStatusCode.TooManyRequests || s == HttpStatusCode.InternalServerError || s == HttpStatusCode.BadGateway ||
        s == HttpStatusCode.ServiceUnavailable || s == HttpStatusCode.GatewayTimeout;

    private static bool IsSafeMethod(HttpMethod m) =>
        m == HttpMethod.Get || m == HttpMethod.Head || m == HttpMethod.Put || m == HttpMethod.Delete || m == HttpMethod.Options;

    /// <summary>Delay before retry number <paramref name="attempt"/> (0-based) when no Retry-After was sent: random(0, min(max, 0.5 s * 2^attempt)).</summary>
    internal TimeSpan Backoff(int attempt)
    {
        var ceiling = Math.Min(_maxRetryDelay.TotalSeconds, 0.5 * Math.Pow(2, Math.Min(attempt, 30)));
        return TimeSpan.FromSeconds(Math.Max(0, ceiling * _jitter()));
    }

    private static double? RetryAfterSeconds(HttpResponseMessage r)
    {
        var ra = r.Headers.RetryAfter;
        if (ra == null) return null;
        if (ra.Delta is { } d) return Math.Max(0, d.TotalSeconds);
        if (ra.Date is { } at) return Math.Max(0, (at - DateTimeOffset.UtcNow).TotalSeconds);
        return null;
    }

    private static Dictionary<string, string> CollectHeaders(HttpResponseMessage r)
    {
        var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in r.Headers) h[kv.Key] = string.Join(", ", kv.Value);
        foreach (var kv in r.Content.Headers) h[kv.Key] = string.Join(", ", kv.Value);
        return h;
    }

    private HttpRequestMessage Clone(HttpRequestMessage src, byte[]? body, string? idempotencyKey)
    {
        var req = new HttpRequestMessage(src.Method, src.RequestUri) { Version = src.Version, VersionPolicy = src.VersionPolicy };
        foreach (var h in src.Headers) req.Headers.TryAddWithoutValidation(h.Key, h.Value);
        foreach (var o in (IDictionary<string, object?>)src.Options) ((IDictionary<string, object?>)req.Options)[o.Key] = o.Value;
        if (body != null)
        {
            var content = new ByteArrayContent(body);
            foreach (var h in src.Content!.Headers) content.Headers.TryAddWithoutValidation(h.Key, h.Value);
            req.Content = content;
        }
        req.Headers.Remove("Authorization");
        req.Headers.TryAddWithoutValidation("Authorization", _authorization);
        req.Headers.Remove("User-Agent");
        req.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
        if (idempotencyKey != null && !req.Headers.Contains(Idempotency.Header))
            req.Headers.TryAddWithoutValidation(Idempotency.Header, idempotencyKey);
        return req;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        byte[]? body = null;
        if (request.Content != null) body = await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

        var timeout = request.Options.TryGetValue(TimeoutKey, out var t) ? t : _timeout;

        string? autoKey = null;
        var hasKey = request.Headers.Contains(Idempotency.Header);
        if (!hasKey && _autoKey && request.Method == HttpMethod.Post)
        {
            autoKey = Idempotency.NewKey();
            hasKey = true;
        }
        var repeatable = IsSafeMethod(request.Method) || hasKey;

        for (var attempt = 0; ; attempt++)
        {
            var canRetry = attempt < _maxRetries;
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (timeout > TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan) attemptCts.CancelAfter(timeout);
            using var clone = Clone(request, body, autoKey);
            var sw = Stopwatch.StartNew();
            HttpResponseMessage? response = null;
            VinocException? failure = null;
            try
            {
                response = await base.SendAsync(clone, attemptCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                failure = new VinocTimeoutException("Request to " + Describe(request) + " timed out after " +
                    timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " s", ex);
            }
            catch (HttpRequestException ex)
            {
                failure = new VinocConnectionException("Connection error calling " + Describe(request) + ": " + ex.Message, ex);
            }
            catch (System.IO.IOException ex)
            {
                failure = new VinocConnectionException("Connection error calling " + Describe(request) + ": " + ex.Message, ex);
            }

            if (failure != null)
            {
                _logger?.Invoke(Describe(request) + " failed (attempt " + (attempt + 1) + "): " + failure.GetType().Name);
                if (!(canRetry && repeatable)) throw failure;
                await _sleep(Backoff(attempt), cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (response == null) throw new InvalidOperationException("no response");
            _logger?.Invoke(Describe(request) + " -> " + (int)response.StatusCode + " (attempt " + (attempt + 1) + ", " + sw.ElapsedMilliseconds + " ms)");

            if (response.IsSuccessStatusCode) return response;

            var status = response.StatusCode;
            var retryAfter = RetryAfterSeconds(response);
            if (canRetry && IsRetryableStatus(status) && (status == HttpStatusCode.TooManyRequests || repeatable))
            {
                TimeSpan delay = retryAfter is { } s
                    ? TimeSpan.FromSeconds(Math.Min(s, _maxRetryDelay.TotalSeconds))
                    : Backoff(attempt);
                response.Dispose();
                await _sleep(delay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            string text;
            Dictionary<string, string> headers;
            try
            {
                text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                headers = CollectHeaders(response);
            }
            finally
            {
                response.Dispose();
            }
            throw VinocApiException.FromResponse((int)status, text, headers, retryAfter);
        }
    }

    private static string Describe(HttpRequestMessage r) => r.Method + " " + (r.RequestUri?.GetLeftPart(UriPartial.Path) ?? "?");
}
