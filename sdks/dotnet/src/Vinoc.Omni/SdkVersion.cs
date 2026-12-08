using System.Reflection;

namespace Vinoc.Omni;

/// <summary>The SDK version (from <c>sdks/VERSION</c>, baked into the assembly at build time).</summary>
public static class SdkVersion
{
    /// <summary>SemVer string, e.g. <c>1.0.0</c>.</summary>
    public static string Value { get; } = Resolve();

    /// <summary>The User-Agent product token: <c>vinoc-omni-dotnet/&lt;version&gt;</c>.</summary>
    public static string UserAgent => "vinoc-omni-dotnet/" + Value;

    private static string Resolve()
    {
        var info = typeof(SdkVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(info)) return "0.0.0";
        var plus = info.IndexOf('+');
        return plus >= 0 ? info.Substring(0, plus) : info;
    }
}
