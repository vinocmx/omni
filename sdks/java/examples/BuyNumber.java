import mx.vinoc.omni.VinocClient;
import mx.vinoc.omni.generated.model.AvailableNumbers;
import mx.vinoc.omni.generated.model.PurchaseBody;

/** Searches available numbers and buys the first one. */
public class BuyNumber {
  public static void main(String[] args) throws Exception {
    try (VinocClient client = VinocClient.builder().build()) {
      String ac = client.companyId();
      AvailableNumbers available = client.numbers().numbersAvailable(ac, "MX", null, null, null, null, 5, null, null);
      System.out.println("available: " + available);
      if (!available.getData().isEmpty()) {
        String e164 = available.getData().get(0).getE164();
        // The same Idempotency-Key is sent on every retry (null: the SDK adds one), so a purchase is never charged twice.
        Object result = client.numbers().numbersPurchase(ac, new PurchaseBody().e164(e164), null);
        System.out.println("purchased " + e164 + ": " + result);
      }
    }
  }
}
