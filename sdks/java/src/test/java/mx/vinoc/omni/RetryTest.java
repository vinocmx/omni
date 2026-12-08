package mx.vinoc.omni;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertNotNull;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.time.Clock;
import java.time.Duration;
import java.time.Instant;
import java.time.ZoneOffset;
import java.util.Collections;
import mx.vinoc.omni.TestServer.Resp;
import mx.vinoc.omni.errors.RateLimitException;
import mx.vinoc.omni.errors.ServerException;
import mx.vinoc.omni.generated.model.SendMessageBody;
import org.junit.jupiter.api.Test;

class RetryTest {
  private static final String ERR503 = "{\"error\":{\"code\":\"upstream_unavailable\",\"message\":\"later\"}}";
  private static final String ERR429 = "{\"error\":{\"code\":\"rate_limited\",\"message\":\"slow\"}}";

  @Test
  void retriesOn429HonouringRetryAfterSeconds() throws Exception {
    Fixtures.RecordingSleeper sl = new Fixtures.RecordingSleeper();
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, sl).build()) {
      s.enqueue(Resp.json(429, ERR429).header("Retry-After", "2"), Resp.json(200, "{\"ok\":true}"));
      // A keyless generated-style POST is still retried on 429 (the request was not processed).
      assertTrue(c.raw().request("POST", "/x", RawRequest.create().header("Idempotency-Key", "k-12345678")).isJsonObject());
      assertEquals(2, s.requests().size());
      assertEquals(Collections.singletonList(2000L), sl.sleeps);
    }
  }

  @Test
  void retryAfterIsCappedByMaxRetryDelay() throws Exception {
    Fixtures.RecordingSleeper sl = new Fixtures.RecordingSleeper();
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, sl).maxRetryDelay(Duration.ofSeconds(5)).build()) {
      s.enqueue(Resp.json(429, ERR429).header("Retry-After", "120"), Resp.json(200, "{}"));
      c.raw().get("/x");
      assertEquals(Collections.singletonList(5000L), sl.sleeps);
    }
  }

  @Test
  void retryAfterHttpDate() throws Exception {
    Fixtures.RecordingSleeper sl = new Fixtures.RecordingSleeper();
    Clock clock = Clock.fixed(Instant.parse("2026-11-12T10:00:00Z"), ZoneOffset.UTC);
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, sl).clock(clock).build()) {
      s.enqueue(Resp.json(429, ERR429).header("Retry-After", "Thu, 12 Nov 2026 10:00:09 GMT"), Resp.json(200, "{}"));
      c.raw().get("/x");
      assertEquals(Collections.singletonList(9000L), sl.sleeps);
    }
  }

  @Test
  void retriesOn503ThenSucceedsWithBackoffJitter() throws Exception {
    Fixtures.RecordingSleeper sl = new Fixtures.RecordingSleeper();
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, sl).build()) {
      s.enqueue(Resp.json(503, ERR503), Resp.json(502, ERR503), Resp.json(200, "{\"ok\":1}"));
      assertEquals(1, c.raw().get("/x").getAsJsonObject().get("ok").getAsInt());
      // FixedRandom(0.5): 0.5 * 500ms * 2^attempt
      assertEquals(java.util.Arrays.asList(250L, 500L), sl.sleeps);
    }
  }

  @Test
  void idempotencyKeyIsStableAcrossRetriesAndPostWithKeyRetriesOn5xx() throws Exception {
    Fixtures.RecordingSleeper sl = new Fixtures.RecordingSleeper();
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, sl).build()) {
      s.enqueue(Resp.json(503, ERR503), Resp.json(429, ERR429), Resp.json(202, "{}"));
      c.messages().messagesSend(Fixtures.AC, new SendMessageBody().to("+521").body("x"), "stable-key-0001");
      assertEquals(3, s.requests().size());
      for (TestServer.Req r : s.requests()) {
        assertEquals("stable-key-0001", r.header("idempotency-key"));
      }
    }
  }

  @Test
  void generatedCallWithoutKeyGetsOneAutomaticallyStableAcrossRetries() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(503, ERR503), Resp.json(202, "{}"));
      c.messages().messagesSend(Fixtures.AC, new SendMessageBody().to("+521").body("x"), null);
      assertEquals(2, s.requests().size());
      String k = s.requests().get(0).header("idempotency-key");
      assertTrue(Idempotency.isValid(k));
      assertEquals(k, s.requests().get(1).header("idempotency-key"));
    }
  }

  @Test
  void automaticKeyIsTheSameOnEveryAttempt() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(500, ERR503), Resp.json(502, ERR503), Resp.json(200, "{}"));
      c.raw().post("/x", Collections.singletonMap("a", 1));
      String k = s.requests().get(0).header("idempotency-key");
      assertNotNull(k);
      assertEquals(3, s.requests().size());
      assertEquals(k, s.requests().get(1).header("idempotency-key"));
      assertEquals(k, s.requests().get(2).header("idempotency-key"));
    }
  }

  @Test
  void keylessPostIsNotRetriedOn500() throws Exception {
    Fixtures.RecordingSleeper sl = new Fixtures.RecordingSleeper();
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, sl).autoIdempotencyKey(false).build()) {
      s.enqueue(Resp.json(500, ERR503), Resp.json(200, "{}"));
      assertThrows(ServerException.class, () -> c.raw().post("/x", Collections.singletonMap("a", 1)));
      assertEquals(1, s.requests().size());
      assertTrue(sl.sleeps.isEmpty());
      assertNull(s.requests().get(0).header("idempotency-key"));
    }
  }

  @Test
  void keylessPostStillRetriedOn429() throws Exception {
    Fixtures.RecordingSleeper sl = new Fixtures.RecordingSleeper();
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, sl).autoIdempotencyKey(false).build()) {
      s.enqueue(Resp.json(429, ERR429), Resp.json(200, "{}"));
      c.raw().post("/x", Collections.singletonMap("a", 1));
      assertEquals(2, s.requests().size());
    }
  }

  @Test
  void retriesExhaustedRaisesTypedError() throws Exception {
    Fixtures.RecordingSleeper sl = new Fixtures.RecordingSleeper();
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, sl).maxRetries(2).build()) {
      s.enqueue(
          Resp.json(429, ERR429).header("Retry-After", "1").header("X-Request-Id", "req-1"),
          Resp.json(429, ERR429).header("Retry-After", "1"),
          Resp.json(429, ERR429).header("Retry-After", "7").header("X-Request-Id", "req-3"));
      RateLimitException e = assertThrows(RateLimitException.class, () -> c.raw().get("/x"));
      assertEquals(3, s.requests().size(), "1 attempt + 2 retries");
      assertEquals(2, sl.sleeps.size());
      assertEquals(7L, e.retryAfter());
      assertEquals("req-3", e.requestId());
    }
  }

  @Test
  void maxRetriesZeroDisablesRetries() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).maxRetries(0).build()) {
      s.enqueue(Resp.json(503, ERR503), Resp.json(200, "{}"));
      assertThrows(ServerException.class, () -> c.raw().get("/x"));
      assertEquals(1, s.requests().size());
    }
  }

  @Test
  void networkErrorsAreRetriedForGetButNotForKeylessPost() {
    Fixtures.RecordingSleeper sl = new Fixtures.RecordingSleeper();
    VinocClient c =
        VinocClient.builder().apiKey(Fixtures.SID, Fixtures.SECRET).baseUrl("http://127.0.0.1:1/api/v1").maxRetries(2)
            .autoIdempotencyKey(false).sleeper(sl).random(new Fixtures.FixedRandom(0.5)).build();
    assertThrows(mx.vinoc.omni.errors.VinocConnectionException.class, () -> c.raw().get("/x"));
    assertEquals(2, sl.sleeps.size(), "GET is replay-safe: 1 attempt + 2 retries");
    sl.sleeps.clear();
    assertThrows(mx.vinoc.omni.errors.VinocConnectionException.class, () -> c.raw().post("/x", Collections.singletonMap("a", 1)));
    assertTrue(sl.sleeps.isEmpty(), "keyless POST is not retried on network errors");
    c.close();
  }
}
