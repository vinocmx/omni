package mx.vinoc.omni;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNotNull;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertSame;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.util.ArrayList;
import java.util.Base64;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import mx.vinoc.omni.TestServer.Resp;
import mx.vinoc.omni.errors.VinocTimeoutException;
import mx.vinoc.omni.errors.AuthenticationException;
import mx.vinoc.omni.generated.ApiClient;
import mx.vinoc.omni.generated.api.CampaignsApi;
import mx.vinoc.omni.generated.api.MessagesApi;
import mx.vinoc.omni.generated.model.ObjectPage;
import mx.vinoc.omni.generated.model.SendMessageBody;
import org.junit.jupiter.api.Test;

class ClientTest {
  private static final String PAGE = "{\"data\":[{\"id\":\"PN1\"}],\"next_cursor\":null}";

  @Test
  void basicAuthHeaderUserAgentAndBaseUrl() throws Exception {
    try (TestServer s = new TestServer();
        VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(200, PAGE));
      ObjectPage page = c.numbers().numbersList(Fixtures.AC, null, null, null, null, 5, null);
      assertEquals(1, page.getData().size());
      TestServer.Req r = s.requests().get(0);
      String expected =
          "Basic " + Base64.getEncoder().encodeToString((Fixtures.SID + ":" + Fixtures.SECRET).getBytes(StandardCharsets.UTF_8));
      assertEquals(expected, r.header("authorization"));
      assertEquals("vinoc-omni-java/" + Fixtures.readVersionFile(), r.header("user-agent"));
      assertEquals("/api/v1/companies/" + Fixtures.AC + "/numbers", r.path);
      assertEquals("5", r.query("limit"));
      assertNull(r.query("cursor"));
    }
  }

  @Test
  void bearerAuthAndUserAgentSuffix() throws Exception {
    try (TestServer s = new TestServer();
        VinocClient c =
            VinocClient.builder().bearerToken("tok-fake-123").baseUrl(s.baseUrl() + "/").userAgentSuffix("MyApp/1.2").build()) {
      s.enqueue(Resp.json(200, PAGE));
      c.numbers().numbersList(Fixtures.AC, null, null, null, null, null, null);
      TestServer.Req r = s.requests().get(0);
      assertEquals("Bearer tok-fake-123", r.header("authorization"));
      assertEquals("vinoc-omni-java/" + Version.VERSION + " MyApp/1.2", r.header("user-agent"));
      assertEquals(s.baseUrl(), c.baseUrl(), "trailing slash trimmed");
    }
  }

  @Test
  void defaultBaseUrlMatchesGeneratedSpecServer() {
    Map<String, String> env = Collections.emptyMap();
    VinocClient c = VinocClient.builder().apiKey(Fixtures.SID, Fixtures.SECRET).environment(env).build();
    assertEquals("https://omni.vinoc.mx/api/v1", c.baseUrl());
    assertEquals(new ApiClient().getBasePath(), c.baseUrl());
    c.close();
  }

  @Test
  void environmentFallback() {
    Map<String, String> env = new HashMap<>();
    env.put("VINOC_KEY_SID", Fixtures.SID);
    env.put("VINOC_KEY_SECRET", Fixtures.SECRET);
    env.put("VINOC_BASE_URL", "http://localhost:9/x/");
    env.put("VINOC_COMPANY_ID", "ACENV");
    VinocClient c = VinocClient.builder().environment(env).build();
    assertEquals("http://localhost:9/x", c.baseUrl());
    assertEquals("ACENV", c.companyId());
    c.close();
  }

  @Test
  void credentialsAreExclusiveAndRequired() {
    assertThrows(
        IllegalArgumentException.class,
        () -> VinocClient.builder().apiKey("a", "b").bearerToken("t").environment(Collections.emptyMap()).build());
    assertThrows(IllegalStateException.class, () -> VinocClient.builder().environment(Collections.emptyMap()).build());
  }

  @Test
  void toStringAndLoggerNeverLeakSecrets() throws Exception {
    List<String> lines = new ArrayList<>();
    try (TestServer s = new TestServer();
        VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).logger(lines::add).build()) {
      String repr = c.toString() + VinocClient.builder().apiKey(Fixtures.SID, Fixtures.SECRET) + c.raw();
      assertFalse(repr.contains(Fixtures.SECRET));
      assertFalse(repr.contains(Fixtures.SID));
      assertTrue(c.toString().contains("***"));
      s.enqueue(Resp.json(401, "{\"error\":{\"code\":\"unauthorized\",\"message\":\"no\"}}"));
      assertThrows(AuthenticationException.class, () -> c.numbers().numbersList(Fixtures.AC, null, null, null, null, null, null));
      assertFalse(lines.isEmpty());
      String all = String.join("\n", lines);
      String b64 = Base64.getEncoder().encodeToString((Fixtures.SID + ":" + Fixtures.SECRET).getBytes(StandardCharsets.UTF_8));
      assertFalse(all.contains(Fixtures.SECRET) || all.contains(Fixtures.SID) || all.contains(b64) || all.contains("Authorization"));
    }
  }

  @Test
  void generatedPostRoundTripWithUserSuppliedIdempotencyKey() throws Exception {
    try (TestServer s = new TestServer();
        VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(202, "{\"id\":\"SM1\"}"));
      c.messages()
          .messagesSend(Fixtures.AC, new SendMessageBody().to("+5215522222222").body("Hola"), "my-own-key-0001");
      TestServer.Req r = s.requests().get(0);
      assertEquals("POST", r.method);
      assertEquals("my-own-key-0001", r.header("idempotency-key"), "user-supplied key wins over the automatic one");
      JsonObject sent = JsonParser.parseString(r.body).getAsJsonObject();
      assertEquals("+5215522222222", sent.get("to").getAsString());
      assertEquals("Hola", sent.get("body").getAsString());
      assertTrue(r.header("content-type").startsWith("application/json"));
    }
  }

  @Test
  void rawPostGetsAutomaticIdempotencyKeyUnlessDisabled() throws Exception {
    try (TestServer s = new TestServer();
        VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build();
        VinocClient off = Fixtures.builder(s, new Fixtures.RecordingSleeper()).autoIdempotencyKey(false).build()) {
      s.enqueue(Resp.json(200, "{\"ok\":true}"), Resp.json(200, "{\"ok\":true}"), Resp.json(200, "{}"), Resp.json(200, "{}"));
      c.raw().post("/companies/" + Fixtures.AC + "/things", Collections.singletonMap("a", 1));
      String key = s.requests().get(0).header("idempotency-key");
      assertNotNull(key);
      assertTrue(Idempotency.isValid(key));
      off.raw().post("/x", Collections.singletonMap("a", 1));
      assertNull(s.requests().get(1).header("idempotency-key"));
      c.raw().get("/x");
      assertNull(s.requests().get(2).header("idempotency-key"), "GET gets no key");
      c.raw().request("POST", "/x", RawRequest.create().header("Idempotency-Key", "caller-key-12345"));
      assertEquals("caller-key-12345", s.requests().get(3).header("idempotency-key"));
    }
  }

  @Test
  void rawExposesIdempotentReplayedHeader() throws Exception {
    try (TestServer s = new TestServer();
        VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(200, "{\"a\":1}").header("Idempotent-Replayed", "true"));
      RawResponse r = c.raw().send("POST", "/x", RawRequest.create().body(Collections.singletonMap("k", "v")));
      assertTrue(r.idempotentReplayed());
      assertEquals(1, r.body().getAsJsonObject().get("a").getAsInt());
    }
  }

  @Test
  void rawQueryAndEmptyBody() throws Exception {
    try (TestServer s = new TestServer();
        VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(204, ""));
      assertTrue(c.raw().request("DELETE", "/things/1", RawRequest.create().query("force", true)).isJsonNull());
      assertEquals("true", s.requests().get(0).query("force"));
    }
  }

  @Test
  void everyGeneratedApiReachableThroughApi() throws Exception {
    try (TestServer s = new TestServer();
        VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      assertSame(c.api(MessagesApi.class), c.messages());
      assertSame(c.api(MessagesApi.class), c.api("Messages"));
      assertNotNull(c.api(CampaignsApi.class));
      assertSame(c.apiClient(), c.api(CampaignsApi.class).getApiClient());
      assertThrows(IllegalArgumentException.class, () -> c.api("NoSuchTag"));
    }
  }

  @Test
  void claveCheckRoundTripAndNewTags() throws Exception {
    try (TestServer s = new TestServer();
        VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(200, "{\"id\":\"VR1\",\"status\":\"approved\",\"valid\":true,\"verification_status\":\"approved\",\"attempts_left\":4}"));
      assertSame(c.clave(), c.api("OmniClave"));
      assertNotNull(c.calls());
      assertNotNull(c.flows());
      assertNotNull(c.masking());
      assertNotNull(c.shortLinks());
      mx.vinoc.omni.generated.model.VerificationCheckResult res =
          c.clave().verificationCheck(Fixtures.AC, "VR1", new mx.vinoc.omni.generated.model.VerificationCheckBody().code("123456"));
      assertTrue(res.getValid());
      assertEquals(4, res.getAttemptsLeft());
      TestServer.Req r = s.requests().get(0);
      assertEquals("POST", r.method);
      assertEquals("/api/v1/companies/" + Fixtures.AC + "/verifications/VR1:check", r.path);
      assertEquals("{\"code\":\"123456\"}", r.body.replace(" ", ""));
      assertNotNull(r.header("idempotency-key"));
    }
  }

  @Test
  void timeoutRaisesTypedError() throws Exception {
    try (TestServer s = new TestServer();
        VinocClient c =
            Fixtures.builder(s, new Fixtures.RecordingSleeper()).timeout(Duration.ofMillis(300)).maxRetries(0).build()) {
      s.enqueue(Resp.json(200, "{}").delay(1500));
      assertThrows(VinocTimeoutException.class, () -> c.raw().get("/slow"));
    }
  }

  @Test
  void connectionRefusedRaisesConnectionError() {
    VinocClient c =
        VinocClient.builder().apiKey(Fixtures.SID, Fixtures.SECRET).baseUrl("http://127.0.0.1:1/api/v1").maxRetries(1)
            .sleeper(new Fixtures.RecordingSleeper()).build();
    assertThrows(mx.vinoc.omni.errors.VinocConnectionException.class, () -> c.raw().get("/x"));
    c.close();
  }
}
