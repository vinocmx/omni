import com.google.gson.JsonObject;
import mx.vinoc.omni.Webhook;
import mx.vinoc.omni.errors.WebhookSignatureException;

/** Verifies a webhook delivery. In a servlet/controller pass the RAW request body and the X-Vinoc-Signature header. */
public class VerifyWebhook {
  public static void main(String[] args) {
    String secret = "whsec_example_not_real";
    String rawBody = "{\"message_id\":\"SM7Q2K9XW4LZ3\",\"status\":\"delivered\"}";
    // A real handler receives this header from the request; here we sign locally to demonstrate.
    String header = Webhook.sign(secret, rawBody, System.currentTimeMillis() / 1000);
    try {
      JsonObject event = Webhook.constructEvent(secret, rawBody, header);
      System.out.println("verified: " + event.get("status").getAsString());
    } catch (WebhookSignatureException e) {
      System.err.println("rejected (" + e.reason().code() + ")"); // answer 400
    }
    System.out.println("valid? " + Webhook.isValid(secret, rawBody, header));
  }
}
