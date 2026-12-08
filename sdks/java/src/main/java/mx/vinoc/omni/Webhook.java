package mx.vinoc.omni;

import com.google.gson.JsonObject;
import com.google.gson.JsonParseException;
import com.google.gson.JsonParser;
import java.nio.charset.StandardCharsets;
import java.security.InvalidKeyException;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.List;
import javax.crypto.Mac;
import javax.crypto.spec.SecretKeySpec;
import mx.vinoc.omni.errors.WebhookSignatureException;
import mx.vinoc.omni.errors.WebhookSignatureException.Reason;

/**
 * Webhook signature verification: header {@code X-Vinoc-Signature: t=<unix>,v1=<hex>[,v1=<hex>...]}, MAC =
 * HMAC-SHA256(secret, {@code "<t>.<raw body bytes>"}). Always pass the RAW body, never a re-serialized object.
 */
public final class Webhook {
  /** Name of the signature header. */
  public static final String SIGNATURE_HEADER = "X-Vinoc-Signature";
  /** Default tolerance for |now - t|, in seconds. */
  public static final long DEFAULT_TOLERANCE_SECONDS = 300;

  private Webhook() {}

  /** Verifies with the default tolerance and the system clock. @throws WebhookSignatureException on failure */
  public static void verify(String secret, String rawBody, String header) {
    verify(secret, utf8(rawBody), header, DEFAULT_TOLERANCE_SECONDS, nowSeconds());
  }

  public static void verify(String secret, byte[] rawBody, String header) {
    verify(secret, rawBody, header, DEFAULT_TOLERANCE_SECONDS, nowSeconds());
  }

  public static void verify(
      String secret, String rawBody, String header, long toleranceSeconds, long nowUnixSeconds) {
    verify(secret, utf8(rawBody), header, toleranceSeconds, nowUnixSeconds);
  }

  /**
   * @param toleranceSeconds maximum accepted |now - t|
   * @param nowUnixSeconds the verifier clock (inject in tests)
   * @throws WebhookSignatureException with reason MALFORMED, EXPIRED or MISMATCH
   */
  public static void verify(
      String secret, byte[] rawBody, String header, long toleranceSeconds, long nowUnixSeconds) {
    if (secret == null || rawBody == null || header == null) {
      throw new WebhookSignatureException(Reason.MALFORMED, "missing secret, body or signature header");
    }
    Long t = null;
    List<byte[]> sigs = new ArrayList<>();
    for (String part : header.split(",", -1)) {
      String p = part.trim();
      int eq = p.indexOf('=');
      if (eq < 0) {
        throw new WebhookSignatureException(Reason.MALFORMED, "malformed signature header");
      }
      String k = p.substring(0, eq);
      String v = p.substring(eq + 1);
      if (k.equals("t")) {
        try {
          t = Long.parseLong(v);
        } catch (NumberFormatException e) {
          throw new WebhookSignatureException(Reason.MALFORMED, "malformed signature header (t)");
        }
      } else if (k.equals("v1")) {
        byte[] d = hexDecode(v);
        if (d == null) {
          throw new WebhookSignatureException(Reason.MALFORMED, "malformed signature header (v1)");
        }
        sigs.add(d);
      }
    }
    if (t == null || sigs.isEmpty()) {
      throw new WebhookSignatureException(Reason.MALFORMED, "signature header needs t and v1");
    }
    if (Math.abs(nowUnixSeconds - t) > toleranceSeconds) {
      throw new WebhookSignatureException(Reason.EXPIRED, "signature timestamp outside tolerance");
    }
    byte[] expected = mac(secret, rawBody, t);
    boolean ok = false;
    for (byte[] s : sigs) {
      ok |= MessageDigest.isEqual(expected, s); // constant time; no short-circuit
    }
    if (!ok) {
      throw new WebhookSignatureException(Reason.MISMATCH, "signature mismatch");
    }
  }

  public static boolean isValid(String secret, String rawBody, String header) {
    return isValid(secret, utf8(rawBody), header, DEFAULT_TOLERANCE_SECONDS, nowSeconds());
  }

  public static boolean isValid(String secret, byte[] rawBody, String header) {
    return isValid(secret, rawBody, header, DEFAULT_TOLERANCE_SECONDS, nowSeconds());
  }

  public static boolean isValid(
      String secret, String rawBody, String header, long toleranceSeconds, long nowUnixSeconds) {
    return isValid(secret, utf8(rawBody), header, toleranceSeconds, nowUnixSeconds);
  }

  public static boolean isValid(
      String secret, byte[] rawBody, String header, long toleranceSeconds, long nowUnixSeconds) {
    try {
      verify(secret, rawBody, header, toleranceSeconds, nowUnixSeconds);
      return true;
    } catch (WebhookSignatureException e) {
      return false;
    }
  }

  /** Produces a header value {@code t=<t>,v1=<hex>} (for tests and local simulators). */
  public static String sign(String secret, String body, long unixSeconds) {
    return sign(secret, utf8(body), unixSeconds);
  }

  public static String sign(String secret, byte[] body, long unixSeconds) {
    return "t=" + unixSeconds + ",v1=" + hexEncode(mac(secret, body, unixSeconds));
  }

  /** Verifies, then parses the body as a JSON object. */
  public static JsonObject constructEvent(String secret, String rawBody, String header) {
    return constructEvent(secret, utf8(rawBody), header, DEFAULT_TOLERANCE_SECONDS, nowSeconds());
  }

  public static JsonObject constructEvent(String secret, byte[] rawBody, String header) {
    return constructEvent(secret, rawBody, header, DEFAULT_TOLERANCE_SECONDS, nowSeconds());
  }

  public static JsonObject constructEvent(
      String secret, String rawBody, String header, long toleranceSeconds, long nowUnixSeconds) {
    return constructEvent(secret, utf8(rawBody), header, toleranceSeconds, nowUnixSeconds);
  }

  public static JsonObject constructEvent(
      String secret, byte[] rawBody, String header, long toleranceSeconds, long nowUnixSeconds) {
    verify(secret, rawBody, header, toleranceSeconds, nowUnixSeconds);
    try {
      return JsonParser.parseString(new String(rawBody, StandardCharsets.UTF_8)).getAsJsonObject();
    } catch (JsonParseException | IllegalStateException e) {
      throw new mx.vinoc.omni.errors.VinocException("webhook body is not a JSON object", e);
    }
  }

  // ---------------------------------------------------------------------------------------------------------------

  private static byte[] mac(String secret, byte[] body, long t) {
    try {
      Mac m = Mac.getInstance("HmacSHA256");
      // An empty key is rejected by SecretKeySpec; HMAC pads with zeros so a single zero byte is equivalent.
      byte[] key = secret.getBytes(StandardCharsets.UTF_8);
      m.init(new SecretKeySpec(key.length == 0 ? new byte[1] : key, "HmacSHA256"));
      m.update((t + ".").getBytes(StandardCharsets.UTF_8));
      return m.doFinal(body);
    } catch (NoSuchAlgorithmException | InvalidKeyException e) {
      throw new IllegalStateException("HmacSHA256 unavailable", e);
    }
  }

  private static byte[] utf8(String s) {
    return s == null ? null : s.getBytes(StandardCharsets.UTF_8);
  }

  private static long nowSeconds() {
    return System.currentTimeMillis() / 1000;
  }

  private static byte[] hexDecode(String s) {
    if ((s.length() & 1) == 1) {
      return null;
    }
    byte[] out = new byte[s.length() / 2];
    for (int i = 0; i < out.length; i++) {
      int hi = Character.digit(s.charAt(2 * i), 16);
      int lo = Character.digit(s.charAt(2 * i + 1), 16);
      if (hi < 0 || lo < 0) {
        return null;
      }
      out[i] = (byte) ((hi << 4) | lo);
    }
    return out;
  }

  private static String hexEncode(byte[] b) {
    StringBuilder sb = new StringBuilder(b.length * 2);
    for (byte x : b) {
      sb.append(Character.forDigit((x >> 4) & 0xF, 16)).append(Character.forDigit(x & 0xF, 16));
    }
    return sb.toString();
  }
}
