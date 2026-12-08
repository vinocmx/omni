using System;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using Xunit;
using System.Collections.Generic;

namespace Vinoc.Omni.Tests;

public class WebhookTests
{
    public static IEnumerable<object[]> Vectors()
    {
        var doc = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared", "webhook-vectors.json")));
        var i = 0;
        foreach (var v in (JArray)doc["vectors"]!) yield return new object[] { i++, (string)v["name"]!, v.ToString() };
    }

    [Theory]
    [MemberData(nameof(Vectors))]
    public void ConformanceVectors(int index, string name, string json)
    {
        _ = index;
        _ = name;
        var v = JObject.Parse(json);
        var secret = (string)v["secret"]!;
        var body = (string)v["body"]!;
        var header = (string)v["header"]!;
        var now = (long)v["now"]!;
        var tolerance = (long)v["tolerance"]!;

        Assert.Equal((bool)v["valid"]!, Webhook.IsValid(secret, body, header, tolerance, now));
        Assert.Equal((bool)v["valid"]!, Webhook.IsValid(secret, Encoding.UTF8.GetBytes(body), header, tolerance, now));
        if ((bool)v["valid"]!)
        {
            Webhook.Verify(secret, body, header, tolerance, now);
            Assert.NotNull(Webhook.ConstructEvent(secret, Encoding.UTF8.GetBytes(body), header, tolerance, now));
        }
        else
        {
            var ex = Assert.Throws<VinocWebhookSignatureException>(() => Webhook.Verify(secret, body, header, tolerance, now));
            Assert.Equal(Enum.Parse<WebhookFailure>((string)v["reason"]!, ignoreCase: true), ex.Reason);
            Assert.IsAssignableFrom<VinocException>(ex);
        }
    }

    [Fact]
    public void SignProducesVerifiableHeaderAndMatchesVector()
    {
        var doc = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared", "webhook-vectors.json")));
        var v = (JObject)doc["vectors"]![0]!;
        var header = Webhook.Sign((string)v["secret"]!, (string)v["body"]!, 1731312000);
        Assert.Equal((string)v["header"]!, header);

        var h = Webhook.Sign("k", "{\"a\":1}", 1000);
        Assert.StartsWith("t=1000,v1=", h);
        Webhook.Verify("k", "{\"a\":1}", h, 300, 1100);
    }

    [Fact]
    public void ConstructEventParsesTheRawBody()
    {
        var body = "{\"status\":\"delivered\",\"segments\":2}";
        var header = Webhook.Sign("whsec_fake", body, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var evt = Webhook.ConstructEvent("whsec_fake", body, header);
        Assert.Equal("delivered", (string?)evt["status"]);
        Assert.Throws<VinocWebhookSignatureException>(() => Webhook.ConstructEvent("other", body, header));
    }

    [Fact]
    public void DefaultToleranceIs300SecondsAgainstTheSystemClock()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.True(Webhook.IsValid("k", "b", Webhook.Sign("k", "b", now - 200)));
        Assert.False(Webhook.IsValid("k", "b", Webhook.Sign("k", "b", now - 400)));
        Assert.False(Webhook.IsValid("k", "b", null));
    }
}
