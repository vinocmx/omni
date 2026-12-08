package mx.vinoc.omni.errors;

import com.google.gson.JsonObject;
import java.util.Collections;
import java.util.List;
import java.util.Map;

/**
 * An HTTP answer with a non-2xx status. Subclasses are chosen by {@code error.code} first, then by status
 * (see {@link ErrorMapper}).
 */
public class VinocApiException extends VinocException {
  private static final long serialVersionUID = 1L;

  private final int status;
  private final String code;
  private final transient JsonObject details;
  private final String requestId;
  private final Long retryAfter;
  private final transient Map<String, List<String>> headers;

  public VinocApiException(
      int status,
      String code,
      String message,
      JsonObject details,
      String requestId,
      Long retryAfter,
      Map<String, List<String>> headers) {
    super(message);
    this.status = status;
    this.code = code;
    this.details = details;
    this.requestId = requestId;
    this.retryAfter = retryAfter;
    this.headers = headers == null ? Collections.emptyMap() : headers;
  }

  /** HTTP status code. */
  public int status() {
    return status;
  }

  /** Stable machine-readable code ({@code http_<status>} when the body was not the error envelope). */
  public String code() {
    return code;
  }

  /** {@code error.details}, or null. */
  public JsonObject details() {
    return details;
  }

  /** Value of the {@code X-Request-Id} response header, or null. */
  public String requestId() {
    return requestId;
  }

  /** {@code Retry-After} in seconds (rounded up), or null. */
  public Long retryAfter() {
    return retryAfter;
  }

  /** Response headers (lower-case names). Never contains request headers. */
  public Map<String, List<String>> headers() {
    return headers;
  }

  @Override
  public String toString() {
    StringBuilder sb =
        new StringBuilder(getClass().getSimpleName())
            .append("(status=")
            .append(status)
            .append(", code=")
            .append(code)
            .append(", message=")
            .append(getMessage());
    if (requestId != null) {
      sb.append(", requestId=").append(requestId);
    }
    return sb.append(')').toString();
  }
}
