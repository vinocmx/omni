package mx.vinoc.omni.errors;

/** A network failure (DNS, connect, reset, TLS) that survived the retries. */
public class VinocConnectionException extends VinocException {
  private static final long serialVersionUID = 1L;

  public VinocConnectionException(String message, Throwable cause) {
    super(message, cause);
  }
}
