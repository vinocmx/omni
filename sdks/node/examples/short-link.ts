// Create a short link and list the company's links. Run: node --experimental-strip-types examples/short-link.ts AC123 https://example.com/offer
import { VinocClient, paginate, type ShortLink, type ShortLinkPage } from '@vinoc/omni';

const [ac, url] = process.argv.slice(2);
if (!ac || !url) throw new Error('usage: short-link.ts <company id> <https url>');

const client = new VinocClient();
const link = await client.shortLinks.shortLinksCreate({ ac, createShortLinkBody: { url } });
console.log(link.shortUrl, '->', link.url);

for await (const item of paginate<ShortLink, ShortLinkPage>((cursor) => client.shortLinks.shortLinksList({ ac, limit: 50, cursor }), { maxItems: 200 })) {
  console.log(item.shortUrl, item.clicks);
}
