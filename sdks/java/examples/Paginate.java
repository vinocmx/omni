import mx.vinoc.omni.Paginator;
import mx.vinoc.omni.VinocClient;

/** Lists every number of the company, lazily, one page of 100 at a time. */
public class Paginate {
  public static void main(String[] args) throws Exception {
    try (VinocClient client = VinocClient.builder().build()) {
      String ac = client.companyId();
      Paginator<Object> numbers =
          Paginator.paginate(cursor -> client.numbers().numbersList(ac, null, null, null, null, 100, cursor), Object.class);
      for (Object n : numbers) {
        System.out.println(n);
      }
      System.out.println("first 5 via stream: " + numbers.stream().limit(5).count());
    }
  }
}
