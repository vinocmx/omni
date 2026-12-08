using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Vinoc.Omni;

/// <summary>Options of <see cref="NumbersWait.WaitForMessageAsync"/>.</summary>
public sealed class WaitOptions
{
    /// <summary>Only messages after this inbound message id or RFC 3339 instant.</summary>
    public string? Since { get; set; }

    /// <summary>Overall time to wait (default 120 s).</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>Length of one server-side long poll (default 25 s; 1..30).</summary>
    public TimeSpan PollTimeout { get; set; } = TimeSpan.FromSeconds(25);

    /// <summary>Only accept messages for which this returns true; others are skipped (the wait continues after them).</summary>
    public Func<JObject, bool>? Match { get; set; }

    /// <summary>Only accept messages whose <c>body</c> matches this regular expression.</summary>
    public Regex? MatchPattern { get; set; }
}

/// <summary>Options of <see cref="NumbersWait.WaitForCodeAsync"/>.</summary>
public sealed class WaitCodeOptions
{
    /// <summary>Only messages after this inbound message id or RFC 3339 instant.</summary>
    public string? Since { get; set; }

    /// <summary>Overall time to wait (default 120 s).</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>Length of one server-side long poll (default 25 s; 1..30).</summary>
    public TimeSpan PollTimeout { get; set; } = TimeSpan.FromSeconds(25);

    /// <summary>Fallback code pattern applied to <c>body</c> when the server found no <c>otp_candidates</c> (default <c>\d{4,8}</c>).</summary>
    public Regex Pattern { get; set; } = new(@"\d{4,8}", RegexOptions.CultureInvariant);
}

/// <summary>
/// Long-poll helpers over <c>GET /companies/{ac}/numbers/{pn}/messages:wait</c> (the OTP flow), built on
/// <see cref="VinocClient.SendAsync(HttpMethod, string, RawRequest?, CancellationToken)"/> so they work before and after the endpoint appears in the generated code.
/// When nothing arrives within <c>Timeout</c> they throw <see cref="VinocTimeoutException"/>.
/// </summary>
public sealed class NumbersWait
{
    private readonly VinocClient _client;

    internal NumbersWait(VinocClient client) => _client = client;

    /// <summary>Waits for the next (matching) inbound message and returns it as a JSON object.</summary>
    public async Task<JObject> WaitForMessageAsync(string ac, string pn, WaitOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new WaitOptions();
        var predicate = options.Match;
        var pattern = options.MatchPattern;
        if (pattern != null)
        {
            var inner = predicate;
            predicate = m => (inner == null || inner(m)) && pattern.IsMatch(BodyOf(m));
        }
        return await PollAsync(ac, pn, options.Since, options.Timeout, options.PollTimeout, predicate, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits for a message carrying a one-time code and returns the code: the first <c>otp_candidates</c> entry, else the first
    /// <see cref="WaitCodeOptions.Pattern"/> match in <c>body</c>. Messages without a code are skipped.
    /// </summary>
    public async Task<string> WaitForCodeAsync(string ac, string pn, WaitCodeOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new WaitCodeOptions();
        string? found = null;
        await PollAsync(ac, pn, options.Since, options.Timeout, options.PollTimeout, m =>
        {
            found = ExtractCode(m, options.Pattern);
            return found != null;
        }, cancellationToken).ConfigureAwait(false);
        return found!;
    }

    private static string BodyOf(JObject m) => m["body"]?.Type == JTokenType.String ? (string)m["body"]! : string.Empty;

    private static string? ExtractCode(JObject m, Regex pattern)
    {
        if (m["otp_candidates"] is JArray arr)
        {
            foreach (var c in arr)
            {
                var s = c.Type == JTokenType.String ? (string?)c : c.Type == JTokenType.Integer ? c.ToString() : null;
                if (!string.IsNullOrEmpty(s)) return s;
            }
        }
        var match = pattern.Match(BodyOf(m));
        return match.Success ? match.Value : null;
    }

    private async Task<JObject> PollAsync(string ac, string pn, string? since, TimeSpan timeout, TimeSpan pollTimeout,
        Func<JObject, bool>? accept, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ac)) throw new ArgumentException("ac is required", nameof(ac));
        if (string.IsNullOrEmpty(pn)) throw new ArgumentException("pn is required", nameof(pn));
        var poll = Math.Clamp((int)Math.Ceiling(pollTimeout.TotalSeconds), 1, 30);
        var path = "/companies/" + Uri.EscapeDataString(ac) + "/numbers/" + Uri.EscapeDataString(pn) + "/messages:wait";
        var clock = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var remaining = timeout - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
                throw new VinocTimeoutException("No message arrived on " + pn + " within " + timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " s");
            var ask = Math.Clamp(Math.Min(poll, (int)Math.Ceiling(remaining.TotalSeconds)), 1, 30);
            var query = new Dictionary<string, object?> { ["timeout"] = ask };
            if (since != null) query["since"] = since;
            var body = await _client.SendAsync(HttpMethod.Get, path, new RawRequest
            {
                Query = query,
                Timeout = TimeSpan.FromSeconds(ask + 10),
            }, ct).ConfigureAwait(false) as JObject;

            var timedOut = body?["timed_out"]?.Type == JTokenType.Boolean && (bool)body["timed_out"]!;
            if (timedOut || body?["data"] is not JObject message) continue;

            if (accept == null || accept(message)) return message;
            if (message["id"]?.Type == JTokenType.String) since = (string?)message["id"];
        }
    }
}
