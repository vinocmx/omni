// Search, then buy a number. Run: node --experimental-strip-types examples/buy-number.ts AC123 MX
import { VinocClient, InsufficientBalanceError } from '@vinoc/omni';

const [ac, country] = process.argv.slice(2);
if (!ac) throw new Error('usage: buy-number.ts <company id> [country]');

const client = new VinocClient();

try {
  const available = (await client.numbers.numbersAvailable({ ac, country: country ?? 'MX', limit: 5 })) as { data?: Array<{ e164?: string }> };
  const e164 = available.data?.[0]?.e164;
  if (!e164) throw new Error('no numbers available');
  const bought = await client.numbers.numbersPurchase({ ac, purchaseBody: { e164, friendlyName: 'Support line' } });
  console.log('purchased', bought);
} catch (e) {
  if (e instanceof InsufficientBalanceError) console.error('top up first:', e.topUp);
  else throw e;
}
