package mx.vinoc.omni;

import java.util.UUID;
import java.util.regex.Pattern;

/** Idempotency-Key helpers. */
public final class Idempotency {
  /** Request header name. */
  public static final String HEADER = "Idempotency-Key";
  /** Response header set to {@code true} when a stored result is replayed. */
  public static final String REPLAYED_HEADER = "Idempotent-Replayed";

  private static final Pattern VALID = Pattern.compile("[A-Za-z0-9\\-_.:]{8,128}");

  private Idempotency() {}

  /** A fresh UUID v4 key (36 chars of {@code [0-9a-f-]}). */
  public static String newKey() {
    return UUID.randomUUID().toString();
  }

  /** True when {@code key} is acceptable to the API (8-128 chars of {@code [A-Za-z0-9-_.:]}). */
  public static boolean isValid(String key) {
    return key != null && VALID.matcher(key).matches();
  }
}
