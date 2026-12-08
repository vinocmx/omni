using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Vinoc.Omni.Tests;

/// <summary>One request the mock server saw.</summary>
public sealed class Seen
{
    public string Method { get; init; } = "";
    public string Path { get; init; } = "";
    public string Query { get; init; } = "";
    public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string Body { get; init; } = "";
    public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;
}

/// <summary>What the mock answers.</summary>
public sealed class Reply
{
    public int Status { get; init; } = 200;
    public string Body { get; init; } = "{}";
    public Dictionary<string, string> Headers { get; init; } = new();
    public TimeSpan Delay { get; init; } = TimeSpan.Zero;
    /// <summary>Drop the TCP connection without answering.</summary>
    public bool Abort { get; init; }

    public static Reply Json(string body, int status = 200) => new() { Status = status, Body = body };
    public static Reply Error(int status, string code, string message = "x", Dictionary<string, string>? headers = null) =>
        new() { Status = status, Body = "{\"error\":{\"code\":\"" + code + "\",\"message\":\"" + message + "\"}}", Headers = headers ?? new() };
}

/// <summary>In-process Kestrel server on 127.0.0.1:0 with a scripted handler. No real network.</summary>
public sealed class MockServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<Seen> _seen = new();
    public string Url { get; }
    public string ApiUrl => Url + "/api/v1";
    public IReadOnlyList<Seen> Requests => _seen.ToArray();

    private MockServer(WebApplication app, string url)
    {
        _app = app;
        Url = url;
    }

    /// <summary>The handler gets the request and its 0-based index.</summary>
    public static async Task<MockServer> StartAsync(Func<Seen, int, Reply> handler)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        MockServer? self = null;
        var counter = -1;
        app.Run(async ctx =>
        {
            string body;
            using (var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8))
                body = await reader.ReadToEndAsync();
            var seen = new Seen
            {
                Method = ctx.Request.Method,
                Path = ctx.Request.Path.Value ?? "",
                Query = ctx.Request.QueryString.Value ?? "",
                Body = body,
            };
            foreach (var h in ctx.Request.Headers) seen.Headers[h.Key] = h.Value.ToString();
            var index = Interlocked.Increment(ref counter);
            self!._seen.Enqueue(seen);
            var reply = handler(seen, index);
            if (reply.Delay > TimeSpan.Zero)
            {
                try { await Task.Delay(reply.Delay, ctx.RequestAborted); }
                catch (OperationCanceledException) { return; }
            }
            if (reply.Abort)
            {
                ctx.Abort();
                return;
            }
            ctx.Response.StatusCode = reply.Status;
            foreach (var h in reply.Headers) ctx.Response.Headers[h.Key] = h.Value;
            if (reply.Body.Length > 0)
            {
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync(reply.Body);
            }
        });
        await app.StartAsync();
        var url = app.Urls.First().TrimEnd('/');
        self = new MockServer(app, url);
        return self;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>Builds clients that never sleep for real and never use real credentials.</summary>
public static class Harness
{
    public const string Sid = "SKtest0123456789";
    /// <summary>A complete Message object (the generated model requires these fields).</summary>
    public static string Msg(string id) =>
        "{\"company_id\":\"AC1\",\"created_at\":\"2026-11-12T10:00:00Z\",\"direction\":\"outbound\",\"encoding\":\"gsm7\",\"events\":[],\"from\":\"+5215511111111\",\"id\":\"" + id +
        "\",\"price_micro\":1000,\"refunded\":false,\"segments\":1,\"source\":\"api\",\"status\":\"delivered\",\"to\":\"+5215522222222\",\"updated_at\":\"2026-11-12T10:00:00Z\"}";

    public const string Secret = "not-a-real-secret-xyz";

    public static VinocClientOptions Options(MockServer? server, List<TimeSpan>? sleeps = null, Action<VinocClientOptions>? configure = null)
    {
        var o = new VinocClientOptions
        {
            ApiKey = new(Sid, Secret),
            BaseUrl = server?.ApiUrl,
            Jitter = () => 1.0, // delay = the full backoff ceiling, so tests can assert it
            Sleep = (d, _) =>
            {
                sleeps?.Add(d);
                return Task.CompletedTask;
            },
            Environment = _ => null,
        };
        configure?.Invoke(o);
        return o;
    }

    public static VinocClient Client(MockServer server, List<TimeSpan>? sleeps = null, Action<VinocClientOptions>? configure = null) =>
        new(Options(server, sleeps, configure));
}
