import mx.vinoc.omni.VinocClient;
import mx.vinoc.omni.errors.BadRequestException;
import mx.vinoc.omni.generated.model.VerificationCheckBody;
import mx.vinoc.omni.generated.model.VerificationCheckResult;
import mx.vinoc.omni.generated.model.VerificationCreate;
import mx.vinoc.omni.generated.model.VerificationObject;

/** Omni Clave: sends a verification code and optionally checks it. Args: {@code +5215512345678 [code]}. */
public class ClaveVerify {
  public static void main(String[] args) throws Exception {
    try (VinocClient client = VinocClient.builder().build()) {
      String ac = client.companyId();
      // null: the SDK adds an Idempotency-Key and reuses it on every retry, so a retried call never sends two codes.
      VerificationObject v = client.clave().verificationsCreate(ac, new VerificationCreate().to(args[0]).codeLength(6), null);
      System.out.println("sent " + v.getId() + " expires " + v.getExpiresAt());
      if (args.length > 1) {
        try {
          VerificationCheckResult r = client.clave().verificationCheck(ac, v.getId(), new VerificationCheckBody().code(args[1]));
          System.out.println(Boolean.TRUE.equals(r.getValid()) ? "approved" : "wrong code, " + r.getAttemptsLeft() + " attempts left");
        } catch (BadRequestException e) {
          System.err.println(e.code() + ": " + e.getMessage());
        }
      }
    }
  }
}
