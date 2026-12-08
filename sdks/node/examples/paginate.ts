// Iterate every number of a company, page by page, lazily. Run: node --experimental-strip-types examples/paginate.ts AC123
import { VinocClient, paginate } from '@vinoc/omni';

const [ac] = process.argv.slice(2);
if (!ac) throw new Error('usage: paginate.ts <company id>');

const client = new VinocClient();
for await (const item of paginate((cursor) => client.numbers.numbersList({ ac, limit: 100, cursor }), { maxItems: 1000 })) {
  console.log(item);
}
