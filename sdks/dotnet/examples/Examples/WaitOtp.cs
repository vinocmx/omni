using System;
using System.Threading;
using System.Threading.Tasks;

namespace Vinoc.Omni.Examples;

/// <summary>Wait for an inbound SMS code on one of your numbers (OTP long poll).</summary>
internal static class WaitOtp
{
    public static async Task RunAsync()
    {
        using var client = new VinocClient();
        var ac = client.CompanyId ?? throw new InvalidOperationException("set VINOC_COMPANY_ID");
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            var code = await client.NumbersWait.WaitForCodeAsync(ac, "+5215500000000",
                new WaitCodeOptions { Timeout = TimeSpan.FromSeconds(90) }, cts.Token);
            Console.WriteLine("code: " + code);
        }
        catch (VinocTimeoutException)
        {
            Console.WriteLine("no code arrived in time");
        }
    }
}
