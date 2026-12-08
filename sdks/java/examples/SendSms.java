import mx.vinoc.omni.VinocClient;
import mx.vinoc.omni.errors.InsufficientBalanceException;
import mx.vinoc.omni.errors.ValidationException;
import mx.vinoc.omni.generated.model.SendMessageBody;

/** Sends one SMS. Reads VINOC_KEY_SID, VINOC_KEY_SECRET and VINOC_COMPANY_ID from the environment. */
public class SendSms {
  public static void main(String[] args) throws Exception {
    try (VinocClient client = VinocClient.builder().build()) {
      SendMessageBody body = new SendMessageBody().to("+5215512345678").body("Hola desde Vinoc Omni");
      client.messages().messagesSend(client.companyId(), body, null); // null: the SDK adds an Idempotency-Key
      System.out.println("queued");
    } catch (InsufficientBalanceException e) {
      System.err.println("top up first: " + e.topUp());
    } catch (ValidationException e) {
      System.err.println("invalid fields: " + e.fields());
    }
  }
}
