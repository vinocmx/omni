using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Vinoc.Omni.Generated.Api;
using Vinoc.Omni.Generated.Model;
using Xunit;

namespace Vinoc.Omni.Tests;

public class ClientTests
{
    private static string Shared(string name) => Path.Combine(AppContext.BaseDirectory, "shared", name);

    [Fact]
    public void VersionMatchesSdksVersionFile()
    {
        var expected = File.ReadAllText(Shared("VERSION")).Trim();
        Assert.Equal(expected, SdkVersion.Value);
        Assert.Equal("vinoc-omni-dotnet/" + expected, SdkVersion.UserAgent);
    }

    [Fact]
    public async Task BasicAuthHeaderUserAgentAndBaseUrl()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Json("{\"data\":[],\"next_cursor\":null}"));
        using var client = Harness.Client(server, configure: o => o.BaseUrl = server.ApiUrl + "/"); // trailing slash trimmed
        await client.SendAsync(HttpMethod.Get, "/ping");

        var r = Assert.Single(server.Requests);
        Assert.Equal("/api/v1/ping", r.Path);
        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(Harness.Sid + ":" + Harness.Secret));
        Assert.Equal(expected, r.Header("Authorization"));
        Assert.Equal("vinoc-omni-dotnet/" + SdkVersion.Value, r.Header("User-Agent"));
        Assert.EndsWith("/api/v1", client.BaseUrl);
    }

    [Fact]
    public async Task BearerAuthAndUserAgentSuffix()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Json("{}"));
        using var client = Harness.Client(server, configure: o =>
        {
            o.ApiKey = null;
            o.BearerToken = "tok_fake_123";
            o.UserAgentSuffix = "MyApp/1.2";
        });
        await client.SendAsync(HttpMethod.Get, "/ping");
        var r = Assert.Single(server.Requests);
        Assert.Equal("Bearer tok_fake_123", r.Header("Authorization"));
        Assert.Equal("vinoc-omni-dotnet/" + SdkVersion.Value + " MyApp/1.2", r.Header("User-Agent"));
    }

    [Fact]
    public void CredentialValidationAndEnvironmentFallback()
    {
        Assert.Throws<ArgumentException>(() => new VinocClient(new VinocClientOptions { Environment = _ => null }));
        Assert.Throws<ArgumentException>(() => new VinocClient(new VinocClientOptions { ApiKey = new("a", "b"), BearerToken = "t" }));

        var env = new Dictionary<string, string>
        {
            ["VINOC_KEY_SID"] = "SKenv",
            ["VINOC_KEY_SECRET"] = "envsecret",
            ["VINOC_BASE_URL"] = "http://127.0.0.1:1/custom/",
            ["VINOC_COMPANY_ID"] = "ACenv1",
        };
        using var client = new VinocClient(new VinocClientOptions { Environment = k => env.GetValueOrDefault(k) });
        Assert.Equal("http://127.0.0.1:1/custom", client.BaseUrl);
        Assert.Equal("ACenv1", client.CompanyId);

        using var defaults = new VinocClient(new VinocClientOptions { ApiKey = new("a", "b"), Environment = _ => null });
        Assert.Equal("https://omni.vinoc.mx/api/v1", defaults.BaseUrl);
        Assert.Null(defaults.CompanyId);
    }

    [Fact]
    public async Task GeneratedSendSmsRoundTrip()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Json("{}", 202));
        using var client = Harness.Client(server);
        await client.Messages.MessagesSendAsync("AC123",
            new SendMessageBody(body: "Hola ñandú", to: "+5215512345678", reference: "r1"));
        await client.Messages.MessagesSendAsync("AC123", new SendMessageBody(body: "x", to: "+5215512345678"), "key-for-this-sms-1");

        Assert.Equal(2, server.Requests.Count);
        var r = server.Requests[0];
        Assert.Equal("POST", r.Method);
        Assert.Equal("/api/v1/companies/AC123/messages", r.Path);
        Assert.Matches("^[A-Za-z0-9_.:-]{8,128}$", r.Header("Idempotency-Key")); // auto-generated
        Assert.Equal("key-for-this-sms-1", server.Requests[1].Header("Idempotency-Key")); // explicit wins
        var json = JObject.Parse(r.Body);
        Assert.Equal("Hola ñandú", (string?)json["body"]);
        Assert.Equal("+5215512345678", (string?)json["to"]);
        Assert.Equal("r1", (string?)json["reference"]);
        Assert.StartsWith("Basic ", r.Header("Authorization"));
    }

    [Fact]
    public async Task GeneratedListNumbersQueryAndDecode()
    {
        await using var server = await MockServer.StartAsync((_, _) =>
            Reply.Json("{\"data\":[{\"e164\":\"+5215500000001\"},{\"e164\":\"+5215500000002\"}],\"next_cursor\":\"c2\"}"));
        using var client = Harness.Client(server);
        var page = await client.Numbers.NumbersListAsync("AC123", limit: 2, cursor: "c1");

        var r = Assert.Single(server.Requests);
        Assert.Equal("GET", r.Method);
        Assert.Equal("/api/v1/companies/AC123/numbers", r.Path);
        Assert.Contains("limit=2", r.Query);
        Assert.Contains("cursor=c1", r.Query);
        Assert.Equal(2, page.Data.Count);
        Assert.Equal("c2", page.NextCursor);
    }

    [Fact]
    public async Task ClaveCheckRoundTripAndNewTags()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Json(
            "{\"id\":\"VR1\",\"status\":\"approved\",\"valid\":true,\"verification_status\":\"approved\",\"attempts_left\":4}"));
        using var client = Harness.Client(server);
        Assert.Same(client.Clave, client.Verify);
        Assert.NotNull(client.Masking);
        Assert.NotNull(client.Calls);
        Assert.NotNull(client.Flows);
        Assert.NotNull(client.ShortLinks);

        var res = await client.Clave.VerificationCheckAsync("AC123", "VR1", new Vinoc.Omni.Generated.Model.VerificationCheckBody(code: "123456"));

        Assert.True(res.Valid);
        Assert.Equal(4, res.AttemptsLeft);
        var r = Assert.Single(server.Requests);
        Assert.Equal("POST", r.Method);
        Assert.Equal("/api/v1/companies/AC123/verifications/VR1:check", r.Path);
        Assert.Equal("123456", (string?)JObject.Parse(r.Body)["code"]);
        Assert.Matches("^[A-Za-z0-9_.:-]{8,128}$", r.Header("Idempotency-Key"));
    }

    [Fact]
    public async Task GeneratedSyncCallsGetTheSameTransport()
    {
        await using var server = await MockServer.StartAsync((_, i) => i == 0
            ? Reply.Error(503, "upstream_unavailable")
            : Reply.Json(Harness.Msg("SM1")));
        var sleeps = new List<TimeSpan>();
        using var client = Harness.Client(server, sleeps);
        var msg = await Task.Run(() => client.Messages.MessageGet("AC1", "SM1")); // sync generated method
        Assert.Equal("SM1", msg.Id);
        Assert.Equal(2, server.Requests.Count);
        Assert.Single(sleeps);
    }

    [Fact]
    public async Task ApiFactoryCachesAndCoversEveryGeneratedApi()
    {
        using var client = new VinocClient(Harness.Options(null));
        Assert.Same(client.Api<MessagesApi>(), client.Messages);
        Assert.Same(client.Api<NumbersApi>(), client.Api<NumbersApi>());
        Assert.Throws<InvalidOperationException>(() => client.Api<string>());

        var apis = typeof(MessagesApi).Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.Namespace == "Vinoc.Omni.Generated.Api" && t.Name.EndsWith("Api", StringComparison.Ordinal))
            .ToList();
        Assert.True(apis.Count >= 10);
        var factory = typeof(VinocClient).GetMethod(nameof(VinocClient.Api))!;
        foreach (var t in apis)
            Assert.NotNull(factory.MakeGenericMethod(t).Invoke(client, null));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task RawRequestQueryBodyAndReplayedHeader()
    {
        await using var server = await MockServer.StartAsync((_, _) => new Reply
        {
            Status = 201,
            Body = "{\"ok\":true}",
            Headers = new() { ["Idempotent-Replayed"] = "true", ["X-Request-Id"] = "req_9" },
        });
        using var client = Harness.Client(server);
        var res = await client.SendWithResponseAsync(HttpMethod.Post, "/companies/AC1/things", new RawRequest
        {
            Query = new Dictionary<string, object?> { ["q"] = "a b&c", ["flag"] = true, ["skip"] = null, ["n"] = 5 },
            Body = new { name = "x", n = 1 },
            IdempotencyKey = "my-own-key-00001",
        });
        Assert.True(res.IdempotentReplayed);
        Assert.Equal(true, (bool?)res.Body!["ok"]);
        var r = Assert.Single(server.Requests);
        Assert.Equal("?q=a%20b%26c&flag=true&n=5", r.Query);
        Assert.Equal("my-own-key-00001", r.Header("Idempotency-Key"));
        Assert.Equal("x", (string?)JObject.Parse(r.Body)["name"]);
    }

    [Fact]
    public async Task ExternalHttpClientIsUsedAndNeverDisposed()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Json("{\"ok\":1}"));
        var calls = 0;
        var external = new HttpClient(new CountingHandler(() => calls++));
        using (var client = new VinocClient(Harness.Options(server), external))
        {
            await client.SendAsync(HttpMethod.Get, "/ping");
        }
        Assert.Equal(1, calls);
        var again = await external.GetAsync(server.ApiUrl + "/ping"); // still alive after client disposal
        Assert.True(again.IsSuccessStatusCode);
    }

    private sealed class CountingHandler : DelegatingHandler
    {
        private readonly Action _hit;
        public CountingHandler(Action hit) : base(new HttpClientHandler()) => _hit = hit;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _hit();
            return base.SendAsync(request, cancellationToken);
        }
    }

    [Fact]
    public async Task DisposedClientRefusesCalls()
    {
        var client = new VinocClient(Harness.Options(null));
        client.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.SendAsync(HttpMethod.Get, "/x"));
    }

    [Fact]
    public async Task SecretsNeverAppearInToStringOrLogs()
    {
        await using var server = await MockServer.StartAsync((_, _) => Reply.Error(401, "unauthorized", "Bad credentials."));
        var log = new List<string>();
        using var client = Harness.Client(server, configure: o =>
        {
            o.Logger = log.Add;
            o.BearerToken = null;
        });
        var ex = await Assert.ThrowsAsync<VinocAuthenticationException>(() => client.SendAsync(HttpMethod.Get, "/x"));

        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(Harness.Sid + ":" + Harness.Secret));
        var everything = string.Join("\n", log) + client + Harness.Options(server) + new VinocApiKey("SKabc", "shh-secret") + ex + ex.Message;
        Assert.NotEmpty(log);
        Assert.DoesNotContain(Harness.Secret, everything);
        Assert.DoesNotContain("shh-secret", everything);
        Assert.DoesNotContain(base64, everything);
        Assert.DoesNotContain("Authorization", everything);
        Assert.Contains("***", client.ToString());

        var bearer = new VinocClientOptions { BearerToken = "tok_super_secret" }.ToString();
        Assert.DoesNotContain("tok_super_secret", bearer);
    }
}
