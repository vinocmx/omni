using System;
using System.Threading.Tasks;
using Vinoc.Omni.Generated.Model;

namespace Vinoc.Omni.Examples;

/// <summary>Omni Clave: send a verification code and check it. Args: <c>clave-verify +5215512345678 [code]</c>.</summary>
internal static class ClaveVerify
{
    public static async Task RunAsync(string[] args)
    {
        using var client = new VinocClient();
        var ac = client.CompanyId ?? throw new InvalidOperationException("set VINOC_COMPANY_ID");
        var to = args.Length > 1 ? args[1] : "+5215512345678";

        // The Idempotency-Key is added automatically and reused on every retry, so a retried call never sends two codes.
        var v = await client.Clave.VerificationsCreateAsync(ac, new VerificationCreate(to: to, codeLength: 6));
        Console.WriteLine($"sent {v.Id} expires {v.ExpiresAt}");

        if (args.Length > 2)
        {
            try
            {
                var r = await client.Clave.VerificationCheckAsync(ac, v.Id, new VerificationCheckBody(code: args[2]));
                Console.WriteLine(r.Valid ? "approved" : $"wrong code, {r.AttemptsLeft} attempts left");
            }
            catch (VinocBadRequestException e)
            {
                Console.Error.WriteLine($"{e.Code}: {e.Message}");
            }
        }
    }
}
