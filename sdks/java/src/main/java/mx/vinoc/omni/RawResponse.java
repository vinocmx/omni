package mx.vinoc.omni;

import com.google.gson.JsonElement;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** A decoded answer from {@link RawClient#send}. */
public final class RawResponse {
  private final int status;
  private final Map<String, List<String>> headers;
  private final JsonElement body;

  RawResponse(int status, Map<String, List<String>> headers, JsonElement body) {
    this.status = status;
    this.headers = headers;
    this.body = body;
  }

  public int status() {
    return status;
  }

  /** Lower-case header names. */
  public Map<String, List<String>> headers() {
    return headers;
  }

  /** First value of a header (case-insensitive), or null. */
  public String header(String name) {
    List<String> v = headers.get(name.toLowerCase(Locale.ROOT));
    return v == null || v.isEmpty() ? null : v.get(0);
  }

  /** Decoded JSON ({@code JsonNull} for an empty body). */
  public JsonElement body() {
    return body;
  }

  /** True when the API replayed a stored result ({@code Idempotent-Replayed: true}). */
  public boolean idempotentReplayed() {
    return "true".equalsIgnoreCase(header(Idempotency.REPLAYED_HEADER));
  }
}
