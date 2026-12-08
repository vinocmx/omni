using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Vinoc.Omni.Tests;

public class RetryTests
{
    private static RawRequest Post() => new() { Body = new { to = "+5215512345678" } };

    [Fact]
    public async Task AutoIdempotencyKeyIsPresentOnPostsAndStableAcrossRetries()
    {
        await using var server = await MockServer.StartAsync((_, i) => i < 2 ? Reply.Error(503, "upstream_unavailable") : Reply.Json("{\"ok\":true}"));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps);
        await client.SendAsync(HttpMethod.Post, "/companies/AC1/messages", Post());

        Assert.Equal(3, server.Requests.Count);
        var keys = server.Requests.Select(r => r.Header("Idempotency-Key")).ToList();
        Assert.NotNull(keys[0]);
        Assert.Matches("^[A-Za-z0-9_.:-]{8,128}$", keys[0]!);
        Assert.All(keys, k => Assert.Equal(keys[0], k));
        Assert.Equal(2, sleeps.Count);
        // Two logical calls get different keys.
        await client.SendAsync(HttpMethod.Post, "/companies/AC1/messages", Post());
        Assert.NotEqual(keys[0], server.Requests.Last().Header("Idempotency-Key"));
    }

    [Fact]
    public async Task UserSuppliedKeyWinsAndGetHasNoKey()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Json("{}"));
        using var client = Harness.Client(server);
        await client.SendAsync(HttpMethod.Post, "/x", new RawRequest { IdempotencyKey = "user-key-12345" });
        await client.SendAsync(HttpMethod.Post, "/x", new RawRequest { Headers = new Dictionary<string, string> { ["Idempotency-Key"] = "header-key-9999" } });
        await client.SendAsync(HttpMethod.Get, "/x");
        Assert.Equal("user-key-12345", server.Requests[0].Header("Idempotency-Key"));
        Assert.Equal("header-key-9999", server.Requests[1].Header("Idempotency-Key"));
        Assert.Null(server.Requests[2].Header("Idempotency-Key"));
    }

    [Fact]
    public async Task AutoIdempotencyCanBeDisabled()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Json("{}"));
        using var client = Harness.Client(server, configure: o => o.AutoIdempotencyKey = false);
        await client.SendAsync(HttpMethod.Post, "/x", Post());
        Assert.Null(Assert.Single(server.Requests).Header("Idempotency-Key"));
    }

    [Fact]
    public async Task NewKeyIsAValidUuid()
    {
        var k = Idempotency.NewKey();
        Assert.True(Guid.TryParse(k, out var g));
        Assert.Equal(4, g.ToString("D")[14] - '0');
        Assert.NotEqual(k, Idempotency.NewKey());
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Retries429WithRetryAfter()
    {
        await using var server = await MockServer.StartAsync((_, i) => i == 0
            ? Reply.Error(429, "rate_limited", "slow", new() { ["Retry-After"] = "7" })
            : Reply.Json("{\"ok\":true}"));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps);
        var body = await client.SendAsync(HttpMethod.Get, "/x");
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(7) }, sleeps);
        Assert.NotNull(body);
    }

    [Fact]
    public async Task RetryAfterIsCappedAtMaxRetryDelay()
    {
        await using var server = await MockServer.StartAsync((_, i) => i == 0
            ? Reply.Error(429, "rate_limited", "slow", new() { ["Retry-After"] = "600" })
            : Reply.Json("{}"));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps, o => o.MaxRetryDelay = TimeSpan.FromSeconds(5));
        await client.SendAsync(HttpMethod.Get, "/x");
        Assert.Equal(TimeSpan.FromSeconds(5), Assert.Single(sleeps));
    }

    [Fact]
    public async Task RetryAfterAsHttpDateIsHonored()
    {
        var at = DateTimeOffset.UtcNow.AddSeconds(20).ToString("R");
        await using var server = await MockServer.StartAsync((_, i) => i == 0
            ? Reply.Error(429, "rate_limited", "slow", new() { ["Retry-After"] = at })
            : Reply.Json("{}"));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps);
        await client.SendAsync(HttpMethod.Get, "/x");
        var s = Assert.Single(sleeps).TotalSeconds;
        Assert.InRange(s, 15, 20.5);
    }

    [Fact]
    public async Task Retries429EvenForPostWithoutKey()
    {
        await using var server = await MockServer.StartAsync((_, i) => i == 0 ? Reply.Error(429, "rate_limited") : Reply.Json("{}"));
        using var client = Harness.Client(server, configure: o => o.AutoIdempotencyKey = false);
        await client.SendAsync(HttpMethod.Post, "/x", Post());
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task Retries503ThenSucceedsWithExponentialFullJitterBackoff()
    {
        await using var server = await MockServer.StartAsync((_, i) => i < 3 ? Reply.Error(503, "upstream_unavailable") : Reply.Json("{\"ok\":true}"));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps); // jitter = 1.0 -> the ceiling: 0.5, 1, 2
        await client.SendAsync(HttpMethod.Get, "/x");
        Assert.Equal(4, server.Requests.Count);
        Assert.Equal(new[] { 0.5, 1.0, 2.0 }, sleeps.Select(s => s.TotalSeconds));
    }

    [Fact]
    public async Task BackoffIsFullJitterAndCapped()
    {
        await using var server = await MockServer.StartAsync((_, i) => i < 3 ? Reply.Error(500, "internal") : Reply.Json("{}"));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps, o =>
        {
            o.Jitter = () => 0.5;
            o.MaxRetryDelay = TimeSpan.FromSeconds(1);
        });
        await client.SendAsync(HttpMethod.Get, "/x");
        Assert.Equal(new[] { 0.25, 0.5, 0.5 }, sleeps.Select(s => s.TotalSeconds));
    }

    [Fact]
    public async Task KeylessPostIsNotRetriedOn500()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Error(500, "internal"));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps, o => o.AutoIdempotencyKey = false);
        await Assert.ThrowsAsync<VinocServerException>(() => client.SendAsync(HttpMethod.Post, "/x", Post()));
        Assert.Single(server.Requests);
        Assert.Empty(sleeps);
    }

    [Fact]
    public async Task PostWithAutoKeyIsRetriedOn500()
    {
        await using var server = await MockServer.StartAsync((_, i) => i == 0 ? Reply.Error(500, "internal") : Reply.Json("{}"));
        using var client = Harness.Client(server);
        await client.SendAsync(HttpMethod.Post, "/x", Post());
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(server.Requests[0].Header("Idempotency-Key"), server.Requests[1].Header("Idempotency-Key"));
    }

    [Fact]
    public async Task BodyIsResentOnRetry()
    {
        await using var server = await MockServer.StartAsync((_, i) => i == 0 ? Reply.Error(503, "x") : Reply.Json("{}"));
        using var client = Harness.Client(server);
        await client.SendAsync(HttpMethod.Post, "/x", Post());
        Assert.Equal(server.Requests[0].Body, server.Requests[1].Body);
        Assert.Contains("+5215512345678", server.Requests[1].Body);
    }

    [Fact]
    public async Task RetriesExhaustedRaisesTheTypedError()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Error(503, "upstream_unavailable", "Try later.", new() { ["X-Request-Id"] = "req_77" }));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps, o => o.MaxRetries = 2);
        var ex = await Assert.ThrowsAsync<VinocServerException>(() => client.SendAsync(HttpMethod.Get, "/x"));
        Assert.Equal(3, server.Requests.Count);
        Assert.Equal(2, sleeps.Count);
        Assert.Equal(503, ex.Status);
        Assert.Equal("upstream_unavailable", ex.Code);
        Assert.Equal("req_77", ex.RequestId);
    }

    [Fact]
    public async Task RateLimitExhaustedExposesRetryAfter()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Error(429, "rate_limited", "Slow down.", new() { ["Retry-After"] = "3" }));
        using var client = Harness.Client(server, configure: o => o.MaxRetries = 1);
        var ex = await Assert.ThrowsAsync<VinocRateLimitException>(() => client.SendAsync(HttpMethod.Get, "/x"));
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(3.0, ex.RetryAfter);
    }

    [Fact]
    public async Task MaxRetriesZeroDisablesRetrying()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Error(429, "rate_limited"));
        using var client = Harness.Client(server, configure: o => o.MaxRetries = 0);
        await Assert.ThrowsAsync<VinocRateLimitException>(() => client.SendAsync(HttpMethod.Get, "/x"));
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task ClientErrorsAreNotRetried()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Error(404, "not_found"));
        using var client = Harness.Client(server);
        await Assert.ThrowsAsync<VinocNotFoundException>(() => client.SendAsync(HttpMethod.Get, "/x"));
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task RetriesAConnectionDropOnGet()
    {
        await using var server = await MockServer.StartAsync((_, i) => i == 0 ? new Reply { Abort = true } : Reply.Json("{\"ok\":true}"));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps);
        await client.SendAsync(HttpMethod.Get, "/x");
        Assert.Equal(2, server.Requests.Count);
        Assert.Single(sleeps);
    }

    [Fact]
    public async Task ConnectionFailureRaisesConnectionException()
    {
        string url;
        await using (var gone = await MockServer.StartAsync((_, _) => Reply.Json("{}"))) url = gone.ApiUrl;
        var sleeps = new List<TimeSpan>();
        using var client = new VinocClient(Harness.Options(null, sleeps, o =>
        {
            o.BaseUrl = url;
            o.MaxRetries = 2;
        }));
        await Assert.ThrowsAsync<VinocConnectionException>(() => client.SendAsync(HttpMethod.Get, "/x"));
        Assert.Equal(2, sleeps.Count);
    }

    [Fact]
    public async Task KeylessPostConnectionErrorIsNotRetried()
    {
        string url;
        await using (var gone = await MockServer.StartAsync((_, _) => Reply.Json("{}"))) url = gone.ApiUrl;
        var sleeps = new List<TimeSpan>();
        using var client = new VinocClient(Harness.Options(null, sleeps, o =>
        {
            o.BaseUrl = url;
            o.AutoIdempotencyKey = false;
        }));
        await Assert.ThrowsAsync<VinocConnectionException>(() => client.SendAsync(HttpMethod.Post, "/x", Post()));
        Assert.Empty(sleeps);
    }

    [Fact]
    public async Task TimeoutRaisesTimeoutException()
    {
        await using var server = await MockServer.StartAsync((_, _) => new Reply { Delay = TimeSpan.FromSeconds(5) });
        using var client = Harness.Client(server, configure: o =>
        {
            o.Timeout = TimeSpan.FromMilliseconds(150);
            o.MaxRetries = 0;
        });
        await Assert.ThrowsAsync<VinocTimeoutException>(() => client.SendAsync(HttpMethod.Get, "/x"));
    }

    [Fact]
    public async Task TimeoutOnGetIsRetriedThenSucceeds()
    {
        await using var server = await MockServer.StartAsync((_, i) => i == 0 ? new Reply { Delay = TimeSpan.FromSeconds(5) } : Reply.Json("{\"ok\":true}"));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps, o => o.Timeout = TimeSpan.FromMilliseconds(150));
        await client.SendAsync(HttpMethod.Get, "/x");
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task GeneratedCallsTimeOutThroughTheSameHandler()
    {
        await using var server = await MockServer.StartAsync((_, _) => new Reply { Delay = TimeSpan.FromSeconds(5) });
        using var client = Harness.Client(server, configure: o =>
        {
            o.Timeout = TimeSpan.FromMilliseconds(150);
            o.MaxRetries = 0;
        });
        await Assert.ThrowsAsync<VinocTimeoutException>(() => client.Messages.MessageGetAsync("AC1", "SM1"));
    }

    [Fact]
    public async Task CallerCancellationIsNotATimeout()
    {
        await using var server = await MockServer.StartAsync((_, _) => new Reply { Delay = TimeSpan.FromSeconds(5) });
        using var client = Harness.Client(server);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SendAsync(HttpMethod.Get, "/x", null, cts.Token));
    }
}
