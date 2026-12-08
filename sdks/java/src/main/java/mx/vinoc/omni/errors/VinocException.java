package mx.vinoc.omni.errors;

/** Base class of every failure raised by the SDK (unchecked). */
public class VinocException extends RuntimeException {
  private static final long serialVersionUID = 1L;

  public VinocException(String message) {
    super(message);
  }

  public VinocException(String message, Throwable cause) {
    super(message, cause);
  }
}
