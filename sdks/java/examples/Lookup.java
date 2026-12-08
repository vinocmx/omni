import mx.vinoc.omni.VinocClient;
import mx.vinoc.omni.generated.model.LookupResponse;

/** Carrier/line lookup of one number. */
public class Lookup {
  public static void main(String[] args) throws Exception {
    try (VinocClient client = VinocClient.builder().build()) {
      LookupResponse r = client.lookups().lookupsCompanyGet(client.companyId(), "+5215512345678", null, null);
      System.out.println(r);
    }
  }
}
