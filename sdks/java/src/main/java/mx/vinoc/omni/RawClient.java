package mx.vinoc.omni;

import com.google.gson.JsonElement;
import com.google.gson.JsonNull;
import com.google.gson.JsonParser;
import java.io.IOException;
import java.util.Locale;
import java.util.Map;
import mx.vinoc.omni.errors.VinocException;
import mx.vinoc.omni.generated.JSON;
import okhttp3.HttpUrl;
import okhttp3.MediaType;
import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.RequestBody;
import okhttp3.Response;
import okhttp3.ResponseBody;

/**
 * Generic request through the SAME transport as the generated API (auth, retries, idempotency, user-agent, error mapping).
 * The escape hatch for endpoints newer than the SDK; returns decoded JSON.
 */
public final class RawClient {
  private static final MediaType JSON_TYPE = MediaType.parse("application/json; charset=utf-8");

  private final OkHttpClient http;
  private final String baseUrl;

  RawClient(OkHttpClient http, String baseUrl) {
    this.http = http;
    this.baseUrl = baseUrl;
  }

  /** Sends {@code method path} and returns status, headers and decoded JSON. Throws typed errors for non-2xx. */
  public RawResponse send(String method, String path, RawRequest options) {
    RawRequest o = options == null ? RawRequest.create() : options;
    HttpUrl parsed = HttpUrl.parse(baseUrl + (path.startsWith("/") ? path : "/" + path));
    if (parsed == null) {
      throw new VinocException("invalid URL: " + baseUrl + path);
    }
    HttpUrl.Builder url = parsed.newBuilder();
    for (Map.Entry<String, Object> q : o.query.entrySet()) {
      url.addQueryParameter(q.getKey(), String.valueOf(q.getValue()));
    }
    String m = method.toUpperCase(Locale.ROOT);
    RequestBody body = null;
    if (o.body != null) {
      String json = o.body instanceof JsonElement ? o.body.toString() : JSON.getGson().toJson(o.body);
      body = RequestBody.create(json, JSON_TYPE);
    } else if (m.equals("POST") || m.equals("PUT") || m.equals("PATCH")) {
      body = RequestBody.create(new byte[0], null);
    }
    Request.Builder rb = new Request.Builder().url(url.build()).method(m, body).header("Accept", "application/json");
    o.headers.forEach(rb::header);
    OkHttpClient client = http;
    if (o.timeout != null) {
      client = http.newBuilder().readTimeout(o.timeout).writeTimeout(o.timeout).build();
    }
    try (Response r = client.newCall(rb.build()).execute()) {
      ResponseBody rbody = r.body();
      String text = rbody == null ? "" : rbody.string();
      JsonElement parsedBody;
      if (text.trim().isEmpty() || r.code() == 204) {
        parsedBody = JsonNull.INSTANCE;
      } else {
        try {
          parsedBody = JsonParser.parseString(text);
        } catch (RuntimeException e) {
          throw new VinocException("response is not valid JSON (HTTP " + r.code() + ")", e);
        }
      }
      return new RawResponse(r.code(), r.headers().toMultimap(), parsedBody);
    } catch (IOException e) {
      // The interceptor maps network failures itself; this only covers a failure while reading the body.
      throw new mx.vinoc.omni.errors.VinocConnectionException("failed to read response: " + e.getMessage(), e);
    }
  }

  /** Like {@link #send} but returns only the decoded JSON. */
  public JsonElement request(String method, String path, RawRequest options) {
    return send(method, path, options).body();
  }

  public JsonElement get(String path) {
    return request("GET", path, null);
  }

  public JsonElement get(String path, Map<String, ?> query) {
    return request("GET", path, RawRequest.create().query(query));
  }

  public JsonElement post(String path, Object body) {
    return request("POST", path, RawRequest.create().body(body));
  }

  /** Paginates a list endpoint that answers {@code {data, next_cursor}}, yielding each element of {@code data}. */
  public Paginator<JsonElement> paginate(String path, Map<String, ?> query) {
    return Paginator.paginate(
        cursor -> {
          RawRequest r = RawRequest.create().query(query);
          if (cursor != null) {
            r.query("cursor", cursor);
          }
          return request("GET", path, r);
        },
        JsonElement.class);
  }
}
