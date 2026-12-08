package mx.vinoc.omni.errors;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.time.Clock;
import java.time.Duration;
import java.time.Instant;
import java.time.ZonedDateTime;
import java.time.format.DateTimeFormatter;
import java.util.Arrays;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;

/** Maps an HTTP error answer to the typed exceptions (shared vectors: {@code conformance/errors.json}). */
public final class ErrorMapper {
  private static final Set<String> IDEMPOTENCY_CODES =
      new HashSet<>(
          Arrays.asList(
              "idempotency_key_required",
              "invalid_idempotency_key",
              "idempotency_key_reuse",
              "idempotency_in_progress"));

  private ErrorMapper() {}

  /** Builds the typed exception for a non-2xx answer. {@code headers} keys are matched case-insensitively. */
  public static VinocApiException map(int status, Map<String, List<String>> headers, String body) {
    return map(status, headers, body, Clock.systemUTC());
  }

  public static VinocApiException map(
      int status, Map<String, List<String>> headers, String body, Clock clock) {
    String code = null;
    String message = null;
    JsonObject details = null;
    if (body != null && !body.isEmpty()) {
      try {
        JsonElement root = JsonParser.parseString(body);
        if (root.isJsonObject() && root.getAsJsonObject().has("error")) {
          JsonElement err = root.getAsJsonObject().get("error");
          if (err.isJsonObject()) {
            JsonObject eo = err.getAsJsonObject();
            code = str(eo.get("code"));
            message = str(eo.get("message"));
            if (eo.has("details") && eo.get("details").isJsonObject()) {
              details = eo.getAsJsonObject("details");
            }
          }
        }
      } catch (RuntimeException ignored) {
        // not JSON: fall through to the http_<status> mapping
      }
    }
    if (code == null) {
      code = "http_" + status;
      message = truncate(body == null ? "" : body.trim());
      details = null;
    }
    if (message == null || message.isEmpty()) {
      message = "HTTP " + status;
    }
    String requestId = header(headers, "x-request-id");
    Long retryAfter = parseRetryAfter(header(headers, "retry-after"), clock);

    if (IDEMPOTENCY_CODES.contains(code)) {
      return new IdempotencyException(status, code, message, details, requestId, retryAfter, headers);
    }
    if ("insufficient_balance".equals(code)) {
      return new InsufficientBalanceException(status, code, message, details, requestId, retryAfter, headers);
    }
    if (status == 422 && "validation_error".equals(code)) {
      return new ValidationException(status, code, message, details, requestId, retryAfter, headers);
    }
    if (status == 400) {
      return new BadRequestException(status, code, message, details, requestId, retryAfter, headers);
    }
    if (status == 401) {
      return new AuthenticationException(status, code, message, details, requestId, retryAfter, headers);
    }
    if (status == 403) {
      return new PermissionDeniedException(status, code, message, details, requestId, retryAfter, headers);
    }
    if (status == 404) {
      return new NotFoundException(status, code, message, details, requestId, retryAfter, headers);
    }
    if (status == 409) {
      return new ConflictException(status, code, message, details, requestId, retryAfter, headers);
    }
    if (status == 429) {
      return new RateLimitException(status, code, message, details, requestId, retryAfter, headers);
    }
    if (status >= 500) {
      return new ServerException(status, code, message, details, requestId, retryAfter, headers);
    }
    return new VinocApiException(status, code, message, details, requestId, retryAfter, headers);
  }

  /**
   * Parses {@code Retry-After}: delta-seconds or an HTTP-date. Returns whole seconds rounded up (never negative), or null
   * when absent or unparseable.
   */
  public static Long parseRetryAfter(String value, Clock clock) {
    if (value == null) {
      return null;
    }
    String v = value.trim();
    if (v.isEmpty()) {
      return null;
    }
    try {
      double secs = Double.parseDouble(v);
      if (Double.isNaN(secs) || Double.isInfinite(secs)) {
        return null;
      }
      return (long) Math.ceil(Math.max(0, secs));
    } catch (NumberFormatException ignored) {
      // maybe an HTTP-date
    }
    try {
      Instant at = ZonedDateTime.parse(v, DateTimeFormatter.RFC_1123_DATE_TIME).toInstant();
      long ms = Duration.between(clock.instant(), at).toMillis();
      return (long) Math.ceil(Math.max(0, ms) / 1000.0);
    } catch (RuntimeException ignored) {
      return null;
    }
  }

  private static String header(Map<String, List<String>> headers, String name) {
    if (headers == null) {
      return null;
    }
    for (Map.Entry<String, List<String>> e : headers.entrySet()) {
      if (e.getKey() != null && e.getKey().toLowerCase(Locale.ROOT).equals(name)) {
        List<String> v = e.getValue();
        return v == null || v.isEmpty() ? null : v.get(0);
      }
    }
    return null;
  }

  private static String str(JsonElement e) {
    return e != null && e.isJsonPrimitive() ? e.getAsString() : null;
  }

  private static String truncate(String s) {
    return s.length() <= 200 ? s : s.substring(0, 200);
  }
}
