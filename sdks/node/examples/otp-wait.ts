// Wait for a one-time code arriving at a number you own (long poll). Run: node --experimental-strip-types examples/otp-wait.ts AC123 +5215500000000
import { VinocClient, VinocTimeoutError } from '@vinoc/omni';

const [ac, pn] = process.argv.slice(2);
if (!ac || !pn) throw new Error('usage: otp-wait.ts <company id> <number>');

const client = new VinocClient();
try {
  const code = await client.waitForCode(ac, pn, { timeout: 90_000 });
  console.log('code:', code);
} catch (e) {
  if (e instanceof VinocTimeoutError) console.error('no code arrived in time');
  else throw e;
}
