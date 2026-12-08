package mx.vinoc.omni;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertInstanceOf;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import java.util.HashMap;
import java.util.Map;
import mx.vinoc.omni.TestServer.Resp;
import mx.vinoc.omni.errors.ErrorMapper;
import mx.vinoc.omni.errors.InsufficientBalanceException;
import mx.vinoc.omni.errors.ValidationException;
import mx.vinoc.omni.errors.VinocApiException;
import mx.vinoc.omni.errors.VinocException;
import org.junit.jupiter.api.Test;

class ErrorsTest {
  /** Conformance class names -> Java classes. */
  private static String javaName(String canonical) {
    switch (canonical) {
      case "ApiError":
        return "VinocApiException";
      case "PermissionError":
        return "PermissionDeniedException";
      default:
        return canonical.replaceAll("Error$", "Exception");
    }
  }

  @Test
  void conformanceCasesThroughTheWholeStack() throws Exception {
    JsonObject root = Fixtures.conformance("errors.json").getAsJsonObject();
    int n = 0;
    for (JsonElement el : root.getAsJsonArray("cases")) {
      JsonObject c = el.getAsJsonObject();
      int status = c.get("status").getAsInt();
      String body = c.has("raw_body") ? c.get("raw_body").getAsString() : c.get("body").toString();
      Resp r = Resp.json(status, body);
      if (c.has("headers")) {
        for (Map.Entry<String, JsonElement> h : c.getAsJsonObject("headers").entrySet()) {
          r.header(h.getKey(), h.getValue().getAsString());
        }
      }
      r.header("X-Request-Id", "req-" + n);
      try (TestServer s = new TestServer(); VinocClient client = Fixtures.builder(s, new Fixtures.RecordingSleeper()).maxRetries(0).build()) {
        s.enqueue(r);
        VinocApiException e = assertThrows(VinocApiException.class, () -> client.raw().get("/x"), c.toString());
        assertEquals(
            "mx.vinoc.omni.errors." + javaName(c.get("class").getAsString()), e.getClass().getName(), c.toString());
        assertEquals(c.get("code").getAsString(), e.code());
        assertEquals(status, e.status());
        assertEquals("req-" + n, e.requestId());
        if (c.has("retry_after")) {
          assertEquals(c.get("retry_after").getAsLong(), e.retryAfter());
        }
        if (c.has("top_up")) {
          assertEquals(c.get("top_up").getAsJsonObject(), ((InsufficientBalanceException) e).topUp());
        }
        if (c.has("fields")) {
          Map<String, String> want = new HashMap<>();
          c.getAsJsonObject("fields").entrySet().forEach(f -> want.put(f.getKey(), f.getValue().getAsString()));
          assertEquals(want, ((ValidationException) e).fields());
        }
        assertFalse(e.toString().toLowerCase().contains("authorization"));
      }
      n++;
    }
    assertTrue(n >= 18);
  }

  @Test
  void generatedCallsRaiseTheSameTypedErrorsWithoutWrapping() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).maxRetries(0).build()) {
      s.enqueue(
          Resp.json(402, "{\"error\":{\"code\":\"insufficient_balance\",\"message\":\"low\",\"details\":{\"top_up\":{\"currency\":\"MXN\"}}}}"));
      InsufficientBalanceException e =
          assertThrows(
              InsufficientBalanceException.class,
              () ->
                  c.messages()
                      .messagesSend(Fixtures.AC, new mx.vinoc.omni.generated.model.SendMessageBody().to("+52").body("x"), null));
      assertEquals("MXN", e.topUp().get("currency").getAsString());
    }
  }

  @Test
  void nonEnvelopeBodyIsTruncatedAndMappedByStatus() {
    StringBuilder big = new StringBuilder();
    for (int i = 0; i < 500; i++) {
      big.append('x');
    }
    VinocApiException e = ErrorMapper.map(504, new HashMap<>(), big.toString());
    assertEquals("http_504", e.code());
    assertEquals(200, e.getMessage().length());
    assertNull(e.details());
    assertInstanceOf(VinocException.class, e);
  }

  @Test
  void retryAfterParsing() {
    java.time.Clock clock = java.time.Clock.fixed(java.time.Instant.parse("2026-11-12T10:00:00Z"), java.time.ZoneOffset.UTC);
    assertEquals(7L, ErrorMapper.parseRetryAfter("7", clock));
    assertEquals(2L, ErrorMapper.parseRetryAfter("1.5", clock));
    assertEquals(0L, ErrorMapper.parseRetryAfter("Thu, 12 Nov 2026 09:00:00 GMT", clock));
    assertNull(ErrorMapper.parseRetryAfter("soon", clock));
    assertNull(ErrorMapper.parseRetryAfter(null, clock));
  }
}
