using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace Vinoc.Omni;

/// <summary>
/// Webhook signature verification. Header <c>X-Vinoc-Signature: t=&lt;unix&gt;,v1=&lt;hex&gt;[,v1=&lt;hex&gt;...]</c>;
/// MAC = HMAC-SHA256(secret, "&lt;t&gt;.&lt;raw body bytes&gt;"). Always pass the RAW request body, never a re-serialized object.
/// </summary>
public static class Webhook
{
    /// <summary>The signature header name.</summary>
    public const string SignatureHeader = "X-Vinoc-Signature";

    /// <summary>Default tolerance (seconds) between the signed timestamp and now.</summary>
    public const long DefaultToleranceSeconds = 300;

    private static byte[] Mac(string secret, byte[] body, long t)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var prefix = Encoding.ASCII.GetBytes(t.ToString(CultureInfo.InvariantCulture) + ".");
        var data = new byte[prefix.Length + body.Length];
        Buffer.BlockCopy(prefix, 0, data, 0, prefix.Length);
        Buffer.BlockCopy(body, 0, data, prefix.Length, body.Length);
        return h.ComputeHash(data);
    }

    /// <summary>Builds a header for <paramref name="body"/> signed at unix time <paramref name="timestamp"/> (tests and local simulators).</summary>
    public static string Sign(string secret, byte[] body, long timestamp) =>
        "t=" + timestamp.ToString(CultureInfo.InvariantCulture) + ",v1=" + Convert.ToHexString(Mac(secret, body, timestamp)).ToLowerInvariant();

    /// <inheritdoc cref="Sign(string, byte[], long)"/>
    public static string Sign(string secret, string body, long timestamp) => Sign(secret, Encoding.UTF8.GetBytes(body), timestamp);

    /// <summary>
    /// Verifies the signature. Throws <see cref="VinocWebhookSignatureException"/> with <c>Reason</c> Malformed, Expired or Mismatch.
    /// </summary>
    /// <param name="secret">The webhook signing secret.</param>
    /// <param name="body">The raw request body.</param>
    /// <param name="header">The <c>X-Vinoc-Signature</c> value.</param>
    /// <param name="toleranceSeconds">Maximum |now - t| (default 300).</param>
    /// <param name="nowUnixSeconds">Verifier clock, unix seconds (default: the system clock).</param>
    public static void Verify(string secret, byte[] body, string? header, long toleranceSeconds = DefaultToleranceSeconds, long? nowUnixSeconds = null)
    {
        if (secret == null) throw new ArgumentNullException(nameof(secret));
        if (body == null) throw new ArgumentNullException(nameof(body));

        long? t = null;
        var sigs = new List<byte[]>();
        foreach (var raw in (header ?? string.Empty).Split(','))
        {
            var part = raw.Trim();
            var eq = part.IndexOf('=');
            if (eq < 0) throw new VinocWebhookSignatureException(WebhookFailure.Malformed, "malformed signature header");
            var key = part.Substring(0, eq);
            var value = part.Substring(eq + 1);
            if (key == "t")
            {
                if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
                    throw new VinocWebhookSignatureException(WebhookFailure.Malformed, "malformed signature header");
                t = parsed;
            }
            else if (key == "v1")
            {
                try { sigs.Add(Convert.FromHexString(value)); }
                catch (FormatException) { throw new VinocWebhookSignatureException(WebhookFailure.Malformed, "malformed signature header"); }
            }
        }
        if (t == null || sigs.Count == 0)
            throw new VinocWebhookSignatureException(WebhookFailure.Malformed, "malformed signature header");

        var now = nowUnixSeconds ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var skew = now - t.Value;
        if (skew < 0) skew = -skew;
        if (skew > toleranceSeconds)
            throw new VinocWebhookSignatureException(WebhookFailure.Expired, "signature timestamp outside tolerance");

        var expected = Mac(secret, body, t.Value);
        var ok = false;
        foreach (var s in sigs)
            ok |= CryptographicOperations.FixedTimeEquals(expected, s);
        if (!ok) throw new VinocWebhookSignatureException(WebhookFailure.Mismatch, "signature mismatch");
    }

    /// <inheritdoc cref="Verify(string, byte[], string?, long, long?)"/>
    public static void Verify(string secret, string body, string? header, long toleranceSeconds = DefaultToleranceSeconds, long? nowUnixSeconds = null) =>
        Verify(secret, Encoding.UTF8.GetBytes(body ?? throw new ArgumentNullException(nameof(body))), header, toleranceSeconds, nowUnixSeconds);

    /// <summary>True when the signature verifies.</summary>
    public static bool IsValid(string secret, byte[] body, string? header, long toleranceSeconds = DefaultToleranceSeconds, long? nowUnixSeconds = null)
    {
        try
        {
            Verify(secret, body, header, toleranceSeconds, nowUnixSeconds);
            return true;
        }
        catch (VinocWebhookSignatureException)
        {
            return false;
        }
    }

    /// <inheritdoc cref="IsValid(string, byte[], string?, long, long?)"/>
    public static bool IsValid(string secret, string body, string? header, long toleranceSeconds = DefaultToleranceSeconds, long? nowUnixSeconds = null) =>
        IsValid(secret, Encoding.UTF8.GetBytes(body ?? string.Empty), header, toleranceSeconds, nowUnixSeconds);

    /// <summary>Verifies, then parses the body as a JSON object.</summary>
    public static JObject ConstructEvent(string secret, byte[] body, string? header, long toleranceSeconds = DefaultToleranceSeconds, long? nowUnixSeconds = null)
    {
        Verify(secret, body, header, toleranceSeconds, nowUnixSeconds);
        try
        {
            return JObject.Parse(Encoding.UTF8.GetString(body));
        }
        catch (Newtonsoft.Json.JsonException ex)
        {
            throw new VinocException("The webhook body is not a JSON object.", ex);
        }
    }

    /// <inheritdoc cref="ConstructEvent(string, byte[], string?, long, long?)"/>
    public static JObject ConstructEvent(string secret, string body, string? header, long toleranceSeconds = DefaultToleranceSeconds, long? nowUnixSeconds = null) =>
        ConstructEvent(secret, Encoding.UTF8.GetBytes(body ?? throw new ArgumentNullException(nameof(body))), header, toleranceSeconds, nowUnixSeconds);
}
