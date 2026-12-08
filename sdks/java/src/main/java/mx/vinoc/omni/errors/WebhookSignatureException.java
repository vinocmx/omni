package mx.vinoc.omni.errors;

/** The webhook signature did not verify. */
public class WebhookSignatureException extends VinocException {
  private static final long serialVersionUID = 1L;

  /** Why verification failed. */
  public enum Reason {
    MALFORMED,
    EXPIRED,
    MISMATCH;

    /** Lower-case name as used by the shared conformance vectors. */
    public String code() {
      return name().toLowerCase(java.util.Locale.ROOT);
    }
  }

  private final Reason reason;

  public WebhookSignatureException(Reason reason, String message) {
    super(message);
    this.reason = reason;
  }

  public Reason reason() {
    return reason;
  }
}
