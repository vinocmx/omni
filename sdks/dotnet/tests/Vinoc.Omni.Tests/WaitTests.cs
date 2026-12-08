using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Vinoc.Omni.Tests;

public class WaitTests
{
    private const string Timed = "{\"timed_out\":true,\"data\":null}";

    private static string Msg(string id, string body, string? otp = null) =>
        "{\"timed_out\":false,\"data\":{\"id\":\"" + id + "\",\"body\":\"" + body + "\",\"otp_candidates\":" +
        (otp == null ? "[]" : "[\"" + otp + "\"]") + "}}";

    [Fact]
    public async Task LoopsOverTimedOutPollsUntilAMessageArrives()
    {
        await using var server = await MockServer.StartAsync((_, i) => Reply.Json(i < 2 ? Timed : Msg("IM1", "hello")));
        using var client = Harness.Client(server);
        var m = await client.NumbersWait.WaitForMessageAsync("AC1", "+5215500000000", new WaitOptions { Since = "IM0" });

        Assert.Equal("IM1", (string?)m["id"]);
        Assert.Equal(3, server.Requests.Count);
        var r = server.Requests[0];
        Assert.Equal("GET", r.Method);
        Assert.Equal("/api/v1/companies/AC1/numbers/+5215500000000/messages:wait", r.Path);
        Assert.Contains("since=IM0", r.Query);
        Assert.Contains("timeout=25", r.Query);
    }

    [Fact]
    public async Task MatchFilterContinuesFromTheSkippedMessageId()
    {
        await using var server = await MockServer.StartAsync((_, i) => Reply.Json(i switch
        {
            0 => Msg("IM1", "spam"),
            1 => Msg("IM2", "also spam"),
            _ => Msg("IM3", "code 482913"),
        }));
        using var client = Harness.Client(server);
        var m = await client.NumbersWait.WaitForMessageAsync("AC1", "+5215500000000",
            new WaitOptions { MatchPattern = new Regex(@"code \d+"), Since = "IM0" });

        Assert.Equal("IM3", (string?)m["id"]);
        Assert.Equal(3, server.Requests.Count);
        Assert.Contains("since=IM0", server.Requests[0].Query);
        Assert.Contains("since=IM1", server.Requests[1].Query);
        Assert.Contains("since=IM2", server.Requests[2].Query);
    }

    [Fact]
    public async Task PredicateMatchWorks()
    {
        await using var server = await MockServer.StartAsync((_, i) => Reply.Json(i == 0 ? Msg("IM1", "no") : Msg("IM2", "yes")));
        using var client = Harness.Client(server);
        var m = await client.NumbersWait.WaitForMessageAsync("AC1", "+5215500000000",
            new WaitOptions { Match = j => (string?)j["body"] == "yes" });
        Assert.Equal("IM2", (string?)m["id"]);
    }

    [Fact]
    public async Task WaitForCodePrefersOtpCandidatesThenRegex()
    {
        await using var server = await MockServer.StartAsync((_, i) => Reply.Json(i switch
        {
            0 => Msg("IM1", "no digits here"),
            1 => Msg("IM2", "Tu codigo es 112233", null),
            _ => Msg("IM3", "x", "998877"),
        }));
        using var client = Harness.Client(server);
        var code = await client.NumbersWait.WaitForCodeAsync("AC1", "+5215500000000");
        Assert.Equal("112233", code); // IM1 had no code and was skipped; IM2 matched the default \d{4,8}

        var viaCandidate = await Harness.Client(server).NumbersWait.WaitForCodeAsync("AC1", "+5215500000000");
        Assert.Equal("998877", viaCandidate);
    }

    [Fact]
    public async Task OverallTimeoutRaisesTimeoutException()
    {
        await using var server = await MockServer.StartAsync((_, _) => new Reply { Body = Timed, Delay = TimeSpan.FromMilliseconds(30) });
        using var client = Harness.Client(server);
        await Assert.ThrowsAsync<VinocTimeoutException>(() => client.NumbersWait.WaitForMessageAsync("AC1", "+5215500000000",
            new WaitOptions { Timeout = TimeSpan.FromMilliseconds(300), PollTimeout = TimeSpan.FromSeconds(1) }));
        Assert.NotEmpty(server.Requests);
    }

    [Fact]
    public async Task AsksForNoMoreThanTheRemainingTime()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Json(Msg("IM1", "x")));
        using var client = Harness.Client(server);
        await client.NumbersWait.WaitForMessageAsync("AC1", "+5215500000000", new WaitOptions { Timeout = TimeSpan.FromSeconds(7) });
        Assert.Contains("timeout=7", server.Requests[0].Query);
    }

    [Fact]
    public async Task CancellationStopsTheWait()
    {
        await using var server = await MockServer.StartAsync((_, _) => new Reply { Body = Timed, Delay = TimeSpan.FromMilliseconds(20) });
        using var client = Harness.Client(server);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.NumbersWait.WaitForMessageAsync("AC1", "+5215500000000", null, cts.Token));
    }

    [Fact]
    public async Task HttpTimeoutOfAPollExceedsThePollTimeout()
    {
        // The default per-attempt timeout (150 ms here) is shorter than the 1 s long poll: the call must still succeed.
        await using var server = await MockServer.StartAsync((_, _) => new Reply { Body = Msg("IM1", "late"), Delay = TimeSpan.FromMilliseconds(400) });
        using var client = Harness.Client(server, configure: o =>
        {
            o.Timeout = TimeSpan.FromMilliseconds(150);
            o.MaxRetries = 0;
        });
        var m = await client.NumbersWait.WaitForMessageAsync("AC1", "+5215500000000", new WaitOptions { PollTimeout = TimeSpan.FromSeconds(1) });
        Assert.Equal("IM1", (string?)m["id"]);
    }
}
