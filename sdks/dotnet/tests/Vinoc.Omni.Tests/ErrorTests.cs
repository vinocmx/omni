using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Vinoc.Omni.Tests;

public class ErrorTests
{
    public static IEnumerable<object[]> Cases()
    {
        var doc = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared", "errors.json")));
        var i = 0;
        foreach (var c in (JArray)doc["cases"]!) yield return new object[] { i++, c.ToString() };
    }

    private static Type ClassFor(string name) =>
        typeof(VinocException).Assembly.GetType("Vinoc.Omni.Vinoc" + name.Substring(0, name.Length - "Error".Length) + "Exception", throwOnError: true)!;

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ConformanceCases(int index, string json)
    {
        _ = index;
        var c = JObject.Parse(json);
        var status = (int)c["status"]!;
        var body = c["raw_body"] != null ? (string)c["raw_body"]! : c["body"]!.ToString(Newtonsoft.Json.Formatting.None);
        var headers = new Dictionary<string, string>();
        if (c["headers"] is JObject h) foreach (var p in h) headers[p.Key] = (string)p.Value!;

        await using var server = await MockServer.StartAsync((_, _) => new Reply { Status = status, Body = body, Headers = headers });
        using var client = Harness.Client(server, configure: o => o.MaxRetries = 0);
        var ex = await Assert.ThrowsAnyAsync<VinocApiException>(() => client.SendAsync(HttpMethod.Get, "/x"));

        Assert.Equal(ClassFor((string)c["class"]!), ex.GetType());
        Assert.Equal((string)c["code"]!, ex.Code);
        Assert.Equal(status, ex.Status);
        if (c["top_up"] != null) Assert.True(JToken.DeepEquals(c["top_up"], ((VinocInsufficientBalanceException)ex).TopUp));
        if (c["fields"] != null) Assert.True(JToken.DeepEquals(c["fields"], ((VinocValidationException)ex).Fields));
        if (c["retry_after"] != null) Assert.Equal((double)c["retry_after"]!, ex.RetryAfter);
        if (c["raw_body"] != null && ((string)c["raw_body"]!).Length > 0) Assert.Contains("Bad Gateway", ex.Message);
    }

    [Fact]
    public async Task GeneratedCallsRaiseTypedErrorsWithRequestId()
    {
        await using var server = await MockServer.StartAsync((_, _) =>
            Reply.Error(404, "not_found", "No such resource.", new() { ["X-Request-Id"] = "req_abc" }));
        using var client = Harness.Client(server);
        var ex = await Assert.ThrowsAsync<VinocNotFoundException>(() => client.Messages.MessageGetAsync("AC1", "SMx"));
        Assert.Equal("req_abc", ex.RequestId);
        Assert.Equal("req_abc", ex.Headers["x-request-id"]);
        Assert.IsAssignableFrom<VinocApiException>(ex);
        Assert.IsAssignableFrom<VinocException>(ex);
    }

    [Fact]
    public async Task NonEnvelopeBodyIsTruncatedTo200Chars()
    {
        await using var server = await MockServer.StartAsync((_, _) => new Reply { Status = 400, Body = new string('x', 500) });
        using var client = Harness.Client(server, configure: o => o.MaxRetries = 0);
        var ex = await Assert.ThrowsAsync<VinocBadRequestException>(() => client.SendAsync(HttpMethod.Get, "/x"));
        Assert.Equal("http_400", ex.Code);
        Assert.Equal(200, ex.Message.Length);
    }

    [Fact]
    public void ToStringHasNoHeaders()
    {
        var ex = VinocApiException.FromResponse(404, "{\"error\":{\"code\":\"not_found\",\"message\":\"gone\"}}",
            new Dictionary<string, string> { ["X-Request-Id"] = "r1", ["Set-Cookie"] = "secret-cookie" });
        var s = ex.ToString();
        Assert.Contains("not_found", s);
        Assert.Contains("r1", s);
        Assert.DoesNotContain("secret-cookie", s);
    }
}
