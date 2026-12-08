// Send an SMS. Run: VINOC_KEY_SID=SK... VINOC_KEY_SECRET=... node --experimental-strip-types examples/send-sms.ts AC123 +5215512345678
import { VinocClient, VinocError } from '@vinoc/omni';

const [ac, to] = process.argv.slice(2);
if (!ac || !to) throw new Error('usage: send-sms.ts <company id> <E.164 destination>');

const client = new VinocClient(); // credentials from VINOC_KEY_SID / VINOC_KEY_SECRET

try {
  // The transport adds a stable Idempotency-Key automatically; pass idempotencyKey to choose your own.
  const message = await client.messages.messagesSend({ ac, sendMessageBody: { to, body: 'Hola desde Vinoc Omni' } });
  console.log('queued', message);
} catch (e) {
  if (e instanceof VinocError) console.error(String(e));
  else throw e;
}
