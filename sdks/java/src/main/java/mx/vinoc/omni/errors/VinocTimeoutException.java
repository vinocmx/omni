package mx.vinoc.omni.errors;

/** The request (or a long-poll wait) timed out. */
public class VinocTimeoutException extends VinocException {
  private static final long serialVersionUID = 1L;

  public VinocTimeoutException(String message, Throwable cause) {
    super(message, cause);
  }

  public VinocTimeoutException(String message) {
    super(message);
  }
}
