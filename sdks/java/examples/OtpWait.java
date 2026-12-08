import com.google.gson.JsonObject;
import java.time.Duration;
import mx.vinoc.omni.NumbersWait;
import mx.vinoc.omni.VinocClient;
import mx.vinoc.omni.errors.VinocTimeoutException;

/** Waits up to two minutes for an SMS on a number you own and prints the OTP code it carries. */
public class OtpWait {
  public static void main(String[] args) throws Exception {
    String number = args.length > 0 ? args[0] : "PN_EXAMPLE";
    try (VinocClient client = VinocClient.builder().build()) {
      NumbersWait.Options opts = NumbersWait.Options.create().timeout(Duration.ofSeconds(120));
      String code = client.numbersWait().waitForCode(client.companyId(), number, opts);
      System.out.println("code: " + code);

      // Or wait for the whole message, filtered:
      JsonObject msg =
          client.numbersWait().waitForMessage(client.companyId(), number, NumbersWait.Options.create().matchRegex("(?i)code"));
      System.out.println(msg);
    } catch (VinocTimeoutException e) {
      System.err.println("no SMS arrived in time");
    }
  }
}
