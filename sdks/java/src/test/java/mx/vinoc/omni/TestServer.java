package mx.vinoc.omni;

import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.ConcurrentLinkedQueue;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.concurrent.Executors;

/** In-process scripted HTTP server (JDK only; no real network). Responses are served in order; requests are recorded. */
final class TestServer implements AutoCloseable {
  /** A scripted response. */
  static final class Resp {
    int status = 200;
    String body = "{}";
    final Map<String, String> headers = new LinkedHashMap<>();
    long delayMillis;

    static Resp json(int status, String body) {
      Resp r = new Resp();
      r.status = status;
      r.body = body;
      r.headers.put("Content-Type", "application/json");
      return r;
    }

    Resp header(String k, String v) {
      headers.put(k, v);
      return this;
    }

    Resp delay(long ms) {
      delayMillis = ms;
      return this;
    }
  }

  /** A recorded request. */
  static final class Req {
    String method;
    String path;
    String rawQuery;
    final Map<String, String> headers = new LinkedHashMap<>(); // lower-case names
    String body;

    String header(String name) {
      return headers.get(name.toLowerCase(Locale.ROOT));
    }

    String query(String name) {
      if (rawQuery == null) {
        return null;
      }
      for (String kv : rawQuery.split("&")) {
        int i = kv.indexOf('=');
        String k = i < 0 ? kv : kv.substring(0, i);
        if (k.equals(name)) {
          return i < 0 ? "" : java.net.URLDecoder.decode(kv.substring(i + 1), StandardCharsets.UTF_8);
        }
      }
      return null;
    }
  }

  private final HttpServer server;
  private final ConcurrentLinkedQueue<Resp> script = new ConcurrentLinkedQueue<>();
  final List<Req> requests = new CopyOnWriteArrayList<>();

  TestServer() throws IOException {
    server = HttpServer.create(new InetSocketAddress(InetAddress.getLoopbackAddress(), 0), 0);
    server.setExecutor(Executors.newCachedThreadPool());
    server.createContext("/", this::handle);
    server.start();
  }

  String baseUrl() {
    return "http://127.0.0.1:" + server.getAddress().getPort() + "/api/v1";
  }

  TestServer enqueue(Resp... rs) {
    for (Resp r : rs) {
      script.add(r);
    }
    return this;
  }

  List<Req> requests() {
    return new ArrayList<>(requests);
  }

  private void handle(HttpExchange ex) throws IOException {
    Req req = new Req();
    req.method = ex.getRequestMethod();
    req.path = ex.getRequestURI().getRawPath();
    req.rawQuery = ex.getRequestURI().getRawQuery();
    ex.getRequestHeaders().forEach((k, v) -> req.headers.put(k.toLowerCase(Locale.ROOT), v.get(0)));
    req.body = new String(readAll(ex.getRequestBody()), StandardCharsets.UTF_8);
    requests.add(req);
    Resp r = script.poll();
    if (r == null) {
      r = Resp.json(599, "{\"error\":{\"code\":\"unscripted\",\"message\":\"no scripted response\"}}");
    }
    if (r.delayMillis > 0) {
      try {
        Thread.sleep(r.delayMillis);
      } catch (InterruptedException ignored) {
        Thread.currentThread().interrupt();
      }
    }
    byte[] out = r.body.getBytes(StandardCharsets.UTF_8);
    for (Map.Entry<String, String> h : r.headers.entrySet()) {
      ex.getResponseHeaders().add(h.getKey(), h.getValue());
    }
    try {
      boolean noBody = r.status == 204 || out.length == 0;
      ex.sendResponseHeaders(r.status, noBody ? -1 : out.length);
      if (!noBody) {
        try (OutputStream os = ex.getResponseBody()) {
          os.write(out);
        }
      }
    } catch (IOException clientGone) {
      // client timed out and hung up
    } finally {
      ex.close();
    }
  }

  private static byte[] readAll(InputStream in) throws IOException {
    ByteArrayOutputStream bo = new ByteArrayOutputStream();
    byte[] buf = new byte[4096];
    int n;
    while ((n = in.read(buf)) > 0) {
      bo.write(buf, 0, n);
    }
    return bo.toByteArray();
  }

  @Override
  public void close() {
    server.stop(0);
    ((java.util.concurrent.ExecutorService) server.getExecutor()).shutdownNow();
  }
}
