using System;

namespace Vinoc.Omni;

/// <summary>Idempotency-Key helpers.</summary>
public static class Idempotency
{
    /// <summary>The HTTP header name.</summary>
    public const string Header = "Idempotency-Key";

    /// <summary>A fresh UUID v4 (36 characters of <c>[0-9a-f-]</c>: valid for the API's 8-128 chars <c>[A-Za-z0-9-_.:]</c> rule).</summary>
    public static string NewKey() => Guid.NewGuid().ToString("D");
}
