// Carrier/number lookup. Run: node --experimental-strip-types examples/lookup.ts AC123 +5215512345678
import { VinocClient } from '@vinoc/omni';

const [ac, number] = process.argv.slice(2);
if (!ac || !number) throw new Error('usage: lookup.ts <company id> <E.164 number>');

const client = new VinocClient();
const result = await client.lookups.lookupsCompanyGet({ ac, number });
console.log(result);
