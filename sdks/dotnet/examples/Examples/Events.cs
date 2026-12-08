using System;
using System.Threading.Tasks;
using Vinoc.Omni.Generated.Model;

namespace Vinoc.Omni.Examples;

/// <summary>
/// Walk the event log with the largest page size. <c>limit</c> is 1 to 200: a larger value is clamped, and 0 or a non-number
/// answers 400 <c>invalid_limit</c> (a <see cref="VinocBadRequestException"/>).
/// </summary>
internal static class Events
{
    public static async Task RunAsync()
    {
        using var client = new VinocClient();
        var ac = client.CompanyId ?? throw new InvalidOperationException("set VINOC_COMPANY_ID");
        try
        {
            await foreach (var e in Pagination.PaginateAsync<EventPage, object>(
                (cursor, ct) => client.Api<Generated.Api.ReportsApi>().EventsListAsync(ac, limit: 200, cursor: cursor, cancellationToken: ct), maxItems: 1000))
            {
                Console.WriteLine(e);
            }
        }
        catch (VinocBadRequestException e) when (e.Code == "invalid_limit")
        {
            Console.Error.WriteLine("limit must be between 1 and 200");
        }
    }
}
