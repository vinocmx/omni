using System;

namespace Vinoc.Omni.Examples;

/// <summary>Verify a webhook delivery (what an ASP.NET Core handler does with the raw body and X-Vinoc-Signature).</summary>
internal static class VerifyWebhook
{
    public static void Run()
    {
        const string secret = "whsec_example_not_a_real_secret";
        const string rawBody = "{\"schema\":1,\"status\":\"delivered\"}";
        var header = Webhook.Sign(secret, rawBody, DateTimeOffset.UtcNow.ToUnixTimeSeconds()); // what Vinoc sends

        try
        {
            var evt = Webhook.ConstructEvent(secret, rawBody, header);
            Console.WriteLine("verified, status = " + evt["status"]);
        }
        catch (VinocWebhookSignatureException e)
        {
            Console.WriteLine("rejected: " + e.Reason); // answer 400
        }
    }
}
