using System;
using System.Threading.Tasks;
using Vinoc.Omni.Generated.Model;

namespace Vinoc.Omni.Examples;

/// <summary>Send an SMS and list the latest messages.</summary>
internal static class SendSms
{
    public static async Task RunAsync()
    {
        using var client = new VinocClient(); // reads VINOC_KEY_SID / VINOC_KEY_SECRET
        var ac = client.CompanyId ?? throw new InvalidOperationException("set VINOC_COMPANY_ID");

        // An Idempotency-Key is added automatically and kept stable across retries, so a retried call never sends twice.
        await client.Messages.MessagesSendAsync(ac,
            new SendMessageBody(body: "Hola desde Vinoc Omni", to: "+5215512345678"));

        // Iterate every message lazily across pages.
        await foreach (var m in Pagination.PaginateAsync<MessagePage, Message>(
            (cursor, ct) => client.Messages.MessagesListAsync(ac, 50, cursor, cancellationToken: ct), maxItems: 100))
        {
            Console.WriteLine($"{m.Id} {m.Status} -> {m.To}");
        }
    }
}
