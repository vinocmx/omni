using System;
using System.Threading.Tasks;
using Vinoc.Omni.Generated.Model;

namespace Vinoc.Omni.Examples;

/// <summary>Search available numbers and buy one.</summary>
internal static class BuyNumber
{
    public static async Task RunAsync()
    {
        using var client = new VinocClient();
        var ac = client.CompanyId ?? throw new InvalidOperationException("set VINOC_COMPANY_ID");

        var available = await client.Numbers.NumbersAvailableAsync(ac, country: "MX", type: "mobile", limit: 5);
        Console.WriteLine(available.ToJson());

        try
        {
            await client.Numbers.NumbersPurchaseAsync(ac, new PurchaseBody(e164: "+5215500000000"));
        }
        catch (VinocInsufficientBalanceException e)
        {
            Console.WriteLine("Top up first: " + e.TopUp);
        }
    }
}
