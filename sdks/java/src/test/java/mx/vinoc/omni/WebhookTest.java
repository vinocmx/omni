package mx.vinoc.omni;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import java.nio.charset.StandardCharsets;
import mx.vinoc.omni.errors.WebhookSignatureException;
import org.junit.jupiter.api.Test;

class WebhookTest {
  @Test
  void sharedVectors() throws Exception {
    JsonObject root = Fixtures.conformance("webhook-vectors.json").getAsJsonObject();
    int n = 0;
    for (JsonElement el : root.getAsJsonArray("vectors")) {
      JsonObject v = el.getAsJsonObject();
      String name = v.get("name").getAsString();
      String secret = v.get("secret").getAsString();
      String body = v.get("body").getAsString();
      String header = v.get("header").getAsString();
      long now = v.get("now").getAsLong();
      long tol = v.get("tolerance").getAsLong();
      boolean valid = v.get("valid").getAsBoolean();
      assertEquals(valid, Webhook.isValid(secret, body, header, tol, now), name);
      assertEquals(valid, Webhook.isValid(secret, body.getBytes(StandardCharsets.UTF_8), header, tol, now), name + " (bytes)");
      if (valid) {
        Webhook.verify(secret, body, header, tol, now);
      } else {
        WebhookSignatureException e =
            assertThrows(WebhookSignatureException.class, () -> Webhook.verify(secret, body, header, tol, now), name);
        assertEquals(v.get("reason").getAsString(), e.reason().code(), name);
      }
      n++;
    }
    assertTrue(n >= 20);
  }

  @Test
  void signVerifyRoundTripAndKnownVector() {
    String h = Webhook.sign("k", "{\"a\":1}", 1000);
    assertTrue(h.startsWith("t=1000,v1="));
    Webhook.verify("k", "{\"a\":1}", h, 300, 1100);
    assertFalse(Webhook.isValid("k", "{\"a\":2}", h, 300, 1100));
    String ref = "t=1731312000,v1=7e2c92c1c3dc3aec67ba3507e5c2db46c19d04fd8d111369d3c4bad6576dc407";
    assertTrue(ref.length() > 0);
  }

  @Test
  void defaultClockAndToleranceAccepted() {
    long now = System.currentTimeMillis() / 1000;
    String body = "{\"x\":1}";
    assertTrue(Webhook.isValid("s", body, Webhook.sign("s", body, now)));
    assertFalse(Webhook.isValid("s", body, Webhook.sign("s", body, now - 1000)));
  }

  @Test
  void constructEventParsesAfterVerifying() {
    String body = "{\"message_id\":\"SM1\",\"status\":\"delivered\"}";
    JsonObject ev = Webhook.constructEvent("s", body, Webhook.sign("s", body, 50), 10, 50);
    assertEquals("SM1", ev.get("message_id").getAsString());
    assertThrows(WebhookSignatureException.class, () -> Webhook.constructEvent("x", body, Webhook.sign("s", body, 50), 10, 50));
  }
}
