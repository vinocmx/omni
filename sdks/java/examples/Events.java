import mx.vinoc.omni.Paginator;
import mx.vinoc.omni.VinocClient;
import mx.vinoc.omni.errors.BadRequestException;

/** Walks the event log with the largest page size (limit is 1 to 200; 0 or a non-number answers 400 invalid_limit). */
public class Events {
  public static void main(String[] args) throws Exception {
    try (VinocClient client = VinocClient.builder().build()) {
      String ac = client.companyId();
      Paginator<Object> events = Paginator.paginate(
          cursor -> client.api(mx.vinoc.omni.generated.api.ReportsApi.class)
              .eventsList(ac, null, null, 200, cursor, null, null, null, null, null, null, null, null, null, null),
          Object.class);
      events.stream().limit(1000).forEach(System.out::println);
    } catch (BadRequestException e) {
      if (!"invalid_limit".equals(e.code())) throw e;
      System.err.println("limit must be between 1 and 200");
    }
  }
}
