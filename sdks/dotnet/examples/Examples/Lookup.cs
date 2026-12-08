using System;
using System.Threading.Tasks;

namespace Vinoc.Omni.Examples;

/// <summary>Look up a phone number.</summary>
internal static class Lookup
{
    public static async Task RunAsync()
    {
        using var client = new VinocClient();
        var ac = client.CompanyId ?? throw new InvalidOperationException("set VINOC_COMPANY_ID");
        var result = await client.Lookups.LookupsCompanyGetAsync(ac, "+5215512345678");
        Console.WriteLine(result.ToJson());
    }
}
