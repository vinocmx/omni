package mx.vinoc.omni;

import java.io.IOException;
import java.io.InterruptedIOException;
import java.time.Clock;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Random;
import java.util.function.Consumer;
import mx.vinoc.omni.errors.ErrorMapper;
import mx.vinoc.omni.errors.VinocConnectionException;
import mx.vinoc.omni.errors.VinocException;
import mx.vinoc.omni.errors.VinocTimeoutException;
import okhttp3.Interceptor;
import okhttp3.Request;
import okhttp3.Response;
import okhttp3.ResponseBody;

/**
 * The transport: an OkHttp application interceptor that adds authentication, the User-Agent and the Idempotency-Key, retries
 * (429/5xx/network, {@code Retry-After}, full-jitter backoff) and turns non-2xx answers into typed
 * {@link mx.vinoc.omni.errors.VinocApiException}s. Every generated call goes through it.
 */
public final class RetryInterceptor implements Interceptor {
  private final String authorization;
  private final String userAgent;
  private final int maxRetries;
  private final long maxRetryDelayMillis;
  private final boolean autoIdempotencyKey;
  private final Sleeper sleeper;
  private final Random random;
  private final Clock clock;
  private final Consumer<String> logger;

  RetryInterceptor(
      String authorization,
      String userAgent,
      int maxRetries,
      long maxRetryDelayMillis,
      boolean autoIdempotencyKey,
      Sleeper sleeper,
      Random random,
      Clock clock,
      Consumer<String> logger) {
    this.authorization = authorization;
    this.userAgent = userAgent;
    this.maxRetries = Math.max(0, maxRetries);
    this.maxRetryDelayMillis = maxRetryDelayMillis;
    this.autoIdempotencyKey = autoIdempotencyKey;
    this.sleeper = sleeper;
    this.random = random;
    this.clock = clock;
    this.logger = logger;
  }

  @Override
  public Response intercept(Chain chain) throws IOException {
    Request.Builder rb = chain.request().newBuilder();
    if (authorization != null) {
      rb.header("Authorization", authorization);
    }
    rb.header("User-Agent", userAgent);
    Request original = chain.request();
    String method = original.method();
    String existing = original.header(Idempotency.HEADER);
    if (autoIdempotencyKey && "POST".equals(method) && (existing == null || existing.isEmpty())) {
      rb.header(Idempotency.HEADER, Idempotency.newKey()); // one key for every attempt of this logical call
    }
    Request request = rb.build();
    boolean replaySafe = isReplaySafe(request);

    for (int attempt = 0; ; attempt++) {
      boolean last = attempt >= maxRetries;
      Response response;
      try {
        response = chain.proceed(request);
      } catch (IOException e) {
        boolean timeout = e instanceof InterruptedIOException;
        log(request, timeout ? "timeout" : "network error " + e.getClass().getSimpleName(), attempt);
        if (last || !replaySafe || chain.call().isCanceled() || Thread.currentThread().isInterrupted()) {
          throw wrap(e, timeout, request);
        }
        pause(backoffMillis(attempt));
        continue;
      }
      if (response.isSuccessful()) {
        log(request, String.valueOf(response.code()), attempt);
        return response;
      }
      int status = response.code();
      log(request, String.valueOf(status), attempt);
      boolean retryable = status == 429 || ((status == 500 || (status >= 502 && status <= 504)) && replaySafe);
      Map<String, List<String>> headers = response.headers().toMultimap();
      String body = readBody(response);
      if (!retryable || last) {
        throw ErrorMapper.map(status, headers, body, clock);
      }
      Long retryAfter = ErrorMapper.parseRetryAfter(response.header("Retry-After"), clock);
      pause(retryAfter != null ? Math.min(maxRetryDelayMillis, retryAfter * 1000L) : backoffMillis(attempt));
    }
  }

  /** GET/HEAD/PUT/DELETE/OPTIONS, or any request carrying an Idempotency-Key. */
  static boolean isReplaySafe(Request r) {
    switch (r.method()) {
      case "GET":
      case "HEAD":
      case "PUT":
      case "DELETE":
      case "OPTIONS":
        return true;
      default:
        String k = r.header(Idempotency.HEADER);
        return k != null && !k.isEmpty();
    }
  }

  /** Full jitter: {@code random(0, min(maxDelay, 0.5s * 2^attempt))}. */
  long backoffMillis(int attempt) {
    double ceiling = Math.min((double) maxRetryDelayMillis, 500.0 * Math.pow(2, Math.min(attempt, 30)));
    return (long) (random.nextDouble() * ceiling);
  }

  private void pause(long millis) {
    try {
      sleeper.sleep(millis);
    } catch (InterruptedException ie) {
      Thread.currentThread().interrupt();
      throw new VinocException("interrupted while waiting to retry", ie);
    }
  }

  private static String readBody(Response response) {
    try (ResponseBody b = response.body()) {
      return b == null ? "" : b.string();
    } catch (IOException e) {
      return "";
    }
  }

  private static VinocException wrap(IOException e, boolean timeout, Request r) {
    String where = r.method() + " " + r.url().encodedPath();
    return timeout
        ? new VinocTimeoutException("request timed out: " + where, e)
        : new VinocConnectionException("connection failed: " + where + " (" + e.getMessage() + ")", e);
  }

  private void log(Request r, String outcome, int attempt) {
    if (logger != null) {
      // Method, path and outcome only: never headers, query strings or bodies.
      logger.accept(
          String.format(
              Locale.ROOT, "%s %s -> %s (attempt %d)", r.method(), r.url().encodedPath(), outcome, attempt + 1));
    }
  }
}
