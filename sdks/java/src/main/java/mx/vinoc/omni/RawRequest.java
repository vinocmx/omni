package mx.vinoc.omni;

import java.time.Duration;
import java.util.LinkedHashMap;
import java.util.Map;

/** Options for {@link RawClient}: query, JSON body, extra headers and a per-request timeout. */
public final class RawRequest {
  final Map<String, Object> query = new LinkedHashMap<>();
  final Map<String, String> headers = new LinkedHashMap<>();
  Object body;
  Duration timeout;

  private RawRequest() {}

  public static RawRequest create() {
    return new RawRequest();
  }

  /** Adds a query parameter; null values are skipped. */
  public RawRequest query(String name, Object value) {
    if (value != null) {
      query.put(name, value);
    }
    return this;
  }

  public RawRequest query(Map<String, ?> params) {
    if (params != null) {
      params.forEach(this::query);
    }
    return this;
  }

  /** JSON body: a Gson {@code JsonElement}, a Map, a model object or anything Gson can serialize. */
  public RawRequest body(Object body) {
    this.body = body;
    return this;
  }

  public RawRequest header(String name, String value) {
    headers.put(name, value);
    return this;
  }

  /** Overrides the read/write timeout for this request only. */
  public RawRequest timeout(Duration timeout) {
    this.timeout = timeout;
    return this;
  }
}
