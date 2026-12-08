using System;
using System.Threading.Tasks;

namespace Vinoc.Omni.Examples;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        // Credentials come from VINOC_KEY_SID / VINOC_KEY_SECRET; VINOC_COMPANY_ID is the company (AC...).
        var name = args.Length > 0 ? args[0] : "";
        switch (name)
        {
            case "send-sms": await SendSms.RunAsync(); return 0;
            case "buy-number": await BuyNumber.RunAsync(); return 0;
            case "lookup": await Lookup.RunAsync(); return 0;
            case "wait-otp": await WaitOtp.RunAsync(); return 0;
            case "verify-webhook": VerifyWebhook.Run(); return 0;
            case "clave-verify": await ClaveVerify.RunAsync(args); return 0;
            case "short-link": await ShortLinkExample.RunAsync(args); return 0;
            case "events": await Events.RunAsync(); return 0;
            case "flows": await Flows.RunAsync(); return 0;
            default:
                Console.Error.WriteLine("usage: Examples <send-sms|buy-number|lookup|wait-otp|verify-webhook|clave-verify|short-link|events|flows>");
                return 2;
        }
    }
}
