package mx.vinoc.omni.errors;

import com.google.gson.JsonObject;
import java.util.List;
import java.util.Map;

/** Code {@code insufficient_balance} (402). */
public class InsufficientBalanceException extends VinocApiException {
  private static final long serialVersionUID = 1L;

  public InsufficientBalanceException(
      int status,
      String code,
      String message,
      JsonObject details,
      String requestId,
      Long retryAfter,
      Map<String, List<String>> headers) {
    super(status, code, message, details, requestId, retryAfter, headers);
  }

  /** {@code details.top_up} ({@code currency}, {@code suggested_minor}), or null. */
  public JsonObject topUp() {
    JsonObject d = details();
    return d != null && d.has("top_up") && d.get("top_up").isJsonObject() ? d.getAsJsonObject("top_up") : null;
  }
}
