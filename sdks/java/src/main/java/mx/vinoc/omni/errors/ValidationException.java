package mx.vinoc.omni.errors;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** 422 {@code validation_error}. */
public class ValidationException extends VinocApiException {
  private static final long serialVersionUID = 1L;

  public ValidationException(
      int status,
      String code,
      String message,
      JsonObject details,
      String requestId,
      Long retryAfter,
      Map<String, List<String>> headers) {
    super(status, code, message, details, requestId, retryAfter, headers);
  }

  /** {@code details.fields}: field name to reason (non-string values are rendered as JSON). */
  public Map<String, String> fields() {
    Map<String, String> out = new LinkedHashMap<>();
    JsonObject d = details();
    if (d != null && d.has("fields") && d.get("fields").isJsonObject()) {
      for (Map.Entry<String, JsonElement> e : d.getAsJsonObject("fields").entrySet()) {
        JsonElement v = e.getValue();
        out.put(e.getKey(), v.isJsonPrimitive() ? v.getAsString() : v.toString());
      }
    }
    return out;
  }
}
