package mx.vinoc.omni.errors;

import com.google.gson.JsonObject;
import java.util.List;
import java.util.Map;

/** 5xx. */
public class ServerException extends VinocApiException {
  private static final long serialVersionUID = 1L;

  public ServerException(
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
