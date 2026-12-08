using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Vinoc.Omni.Generated.Model;
using Xunit;

namespace Vinoc.Omni.Tests;

public class PaginationTests
{
    private static Reply PageFor(Seen r)
    {
        var cursor = r.Query.Contains("cursor=p2") ? "p2" : r.Query.Contains("cursor=p3") ? "p3" : "";
        return cursor switch
        {
            "" => Reply.Json("{\"data\":[" + Harness.Msg("SM1") + "," + Harness.Msg("SM2") + "],\"next_cursor\":\"p2\"}"),
            "p2" => Reply.Json("{\"data\":[" + Harness.Msg("SM3") + "," + Harness.Msg("SM4") + "],\"next_cursor\":\"p3\"}"),
            _ => Reply.Json("{\"data\":[" + Harness.Msg("SM5") + "],\"next_cursor\":null}"),
        };
    }

    [Fact]
    public async Task IteratesThreePagesOfAGeneratedListLazily()
    {
        await using var server = await MockServer.StartAsync((r, _) => PageFor(r));
        using var client = Harness.Client(server);
        var ids = new List<string>();
        await foreach (var m in Pagination.PaginateAsync<MessagePage, Message>((cursor, ct) => client.Messages.MessagesListAsync("AC1", 2, cursor, cancellationToken: ct)))
            ids.Add(m.Id);
        Assert.Equal(new[] { "SM1", "SM2", "SM3", "SM4", "SM5" }, ids);
        Assert.Equal(3, server.Requests.Count);
        Assert.DoesNotContain("cursor", server.Requests[0].Query);
        Assert.Contains("cursor=p2", server.Requests[1].Query);
        Assert.Contains("cursor=p3", server.Requests[2].Query);
    }

    [Fact]
    public async Task StopsEarlyWithMaxItemsAndDoesNotFetchMore()
    {
        await using var server = await MockServer.StartAsync((r, _) => PageFor(r));
        using var client = Harness.Client(server);
        var items = new List<Message>();
        await foreach (var m in Pagination.PaginateAsync<MessagePage, Message>((c, ct) => client.Messages.MessagesListAsync("AC1", 2, c, cancellationToken: ct), maxItems: 3))
            items.Add(m);
        Assert.Equal(3, items.Count);
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task SyncIterationAndPageLevelIteration()
    {
        await using var server = await MockServer.StartAsync((r, _) => PageFor(r));
        using var client = Harness.Client(server);
        var ids = Pagination.Paginate<MessagePage, Message>(c => client.Messages.MessagesList("AC1", 2, c)).Select(m => m.Id).ToList();
        Assert.Equal(5, ids.Count);

        var pages = Pagination.Pages<MessagePage>(c => client.Messages.MessagesList("AC1", 2, c)).ToList();
        Assert.Equal(3, pages.Count);
        Assert.Equal(new[] { 2, 2, 1 }, pages.Select(p => p.Data.Count));
    }

    [Fact]
    public async Task PagesAsyncYieldsWholePages()
    {
        await using var server = await MockServer.StartAsync((r, _) => PageFor(r));
        using var client = Harness.Client(server);
        var n = 0;
        await foreach (var p in Pagination.PagesAsync<MessagePage>((c, ct) => client.Messages.MessagesListAsync("AC1", 2, c, cancellationToken: ct)))
            n += p.Data.Count;
        Assert.Equal(5, n);
    }

    [Fact]
    public async Task RawListIterationOverAnyEndpoint()
    {
        await using var server = await MockServer.StartAsync((r, _) => PageFor(r));
        using var client = Harness.Client(server);
        var ids = new List<string?>();
        await foreach (var item in client.PaginateAsync("/companies/AC1/messages", new Dictionary<string, object?> { ["limit"] = 2 }))
            ids.Add((string?)item["id"]);
        Assert.Equal(5, ids.Count);
        Assert.All(server.Requests, r => Assert.Contains("limit=2", r.Query));
    }

    [Fact]
    public async Task NeverLoopsOnARepeatedCursor()
    {
        var calls = 0;
        var items = new List<string>();
        await foreach (var s in Pagination.PaginateAsync<Page, string>((c, _) =>
        {
            calls++;
            return Task.FromResult(new Page { Data = new List<string> { "a" + calls }, NextCursor = "same" });
        }))
            items.Add(s);
        Assert.Equal(2, calls); // first page (null cursor) then "same" once; the second "same" is refused
        Assert.Equal(new[] { "a1", "a2" }, items);
    }

    [Fact]
    public async Task EmptyCursorStopsAndEmptyPagesAreFine()
    {
        var calls = 0;
        var n = 0;
        await foreach (var _ in Pagination.PaginateAsync<Page, string>((c, _) =>
        {
            calls++;
            return Task.FromResult(new Page { Data = new List<string>(), NextCursor = "" });
        }))
            n++;
        Assert.Equal(1, calls);
        Assert.Equal(0, n);
    }

    [Fact]
    public async Task HonorsCancellation()
    {
        using var cts = new CancellationTokenSource();
        var seen = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in Pagination.PaginateAsync<Page, string>(
                (c, _) => Task.FromResult(new Page { Data = new List<string> { "x" }, NextCursor = Guid.NewGuid().ToString() }),
                cancellationToken: cts.Token))
            {
                if (++seen == 3) cts.Cancel();
            }
        });
    }

    private sealed class Page
    {
        public List<string> Data { get; set; } = new();
        public string? NextCursor { get; set; }
    }

    [Fact]
    public async Task ExplicitSelectorsWorkForForeignPageShapes()
    {
        var n = 0;
        await foreach (var x in Pagination.PaginateAsync<int[], int>(
            (c, _) => Task.FromResult(c == null ? new[] { 1, 2 } : new[] { 3 }),
            items: p => p, nextCursor: p => p.Length == 2 ? "more" : null))
            n += x;
        Assert.Equal(6, n);
        await Task.CompletedTask;
    }
}
