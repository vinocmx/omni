import mx.vinoc.omni.Paginator;
import mx.vinoc.omni.VinocClient;
import mx.vinoc.omni.generated.model.CreateShortLinkBody;
import mx.vinoc.omni.generated.model.ShortLink;

/** Creates a short link and lists the company's links. Args: {@code https://example.com/offer}. */
public class ShortLinkExample {
  public static void main(String[] args) throws Exception {
    try (VinocClient client = VinocClient.builder().build()) {
      String ac = client.companyId();
      ShortLink link = client.shortLinks().shortLinksCreate(ac, new CreateShortLinkBody().url(args[0]));
      System.out.println(link.getShortUrl() + " -> " + link.getUrl());
      Paginator<ShortLink> links =
          Paginator.paginate(cursor -> client.shortLinks().shortLinksList(ac, 50, cursor, null), ShortLink.class);
      links.stream().limit(200).forEach(l -> System.out.println(l.getShortUrl() + " " + l.getClicks()));
    }
  }
}
