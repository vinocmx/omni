// Omni Clave: send a verification code and check it. Run: node --experimental-strip-types examples/clave-verify.ts AC123 +5215512345678 123456
import { VinocClient, BadRequestError } from '@vinoc/omni';

const [ac, to, code] = process.argv.slice(2);
if (!ac || !to) throw new Error('usage: clave-verify.ts <company id> <E.164 number> [code to check]');

const client = new VinocClient();

// Start a verification. The transport adds a stable Idempotency-Key, so a retried call never sends two codes.
const verification = await client.clave.verificationsCreate({ ac, verificationCreate: { to, codeLength: 6 } });
console.log('sent', verification.id, 'expires', verification.expiresAt);

if (code) {
  try {
    const result = await client.clave.verificationCheck({ ac, id: verification.id, verificationCheckBody: { code } });
    console.log(result.valid ? 'approved' : `wrong code, ${result.attemptsLeft} attempts left`);
  } catch (e) {
    if (e instanceof BadRequestError) console.error(e.code, e.message);
    else throw e;
  }
}
