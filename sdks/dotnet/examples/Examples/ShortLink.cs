using System;
using System.Threading.Tasks;
using Vinoc.Omni.Generated.Model;

namespace Vinoc.Omni.Examples;

/// <summary>Create a short link and list the company's links. Args: <c>short-link https://example.com/offer</c>.</summary>
internal static class ShortLinkExample
{
    public static async Task RunAsync(string[] args)
    {
        using var client = new VinocClient();
        var ac = client.CompanyId ?? throw new InvalidOperationException("set VINOC_COMPANY_ID");

        var link = await client.ShortLinks.ShortLinksCreateAsync(ac, new CreateShortLinkBody(url: args.Length > 1 ? args[1] : "https://example.com"));
        Console.WriteLine($"{link.ShortUrl} -> {link.Url}");

        await foreach (var l in Pagination.PaginateAsync<ShortLinkPage, ShortLink>(
            (cursor, ct) => client.ShortLinks.ShortLinksListAsync(ac, 50, cursor, cancellationToken: ct), maxItems: 200))
        {
            Console.WriteLine($"{l.ShortUrl} {l.Clicks}");
        }
    }
}
