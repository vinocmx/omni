package mx.vinoc.omni.errors;

import com.google.gson.JsonObject;
import java.util.List;
import java.util.Map;

/** idempotency_key_required, invalid_idempotency_key, idempotency_key_reuse or idempotency_in_progress. */
public class IdempotencyException extends VinocApiException {
  private static final long serialVersionUID = 1L;

  public IdempotencyException(
      int status,
      String code,
      String message,
      JsonObject details,
      String requestId,
      Long retryAfter,
      Map<String, List<String>> headers) {
    super(status, code, message, details, requestId, retryAfter, headers);
  }
}
