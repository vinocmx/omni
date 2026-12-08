// Regenerates webhook-vectors.json with the platform's algorithm (crates/auth/src/webhook.rs): header `t=<unix>,v1=<hex>` where
// v1 = HMAC-SHA256(secret, "<t>.<body>"). Run in the pinned node container: node sdks/conformance/make-webhook-vectors.mjs
import { createHmac } from 'node:crypto';
import { writeFileSync } from 'node:fs';
const sign = (secret, body, t) => createHmac('sha256', secret).update(`${t}.`).update(body).digest('hex');
const secret = 'whsec_test_0123456789abcdef0123456789abcdef01234567';
const old = 'whsec_old_0123456789abcdef0123456789abcdef012345678';
const body = '{"schema":1,"message_id":"SM7Q2K9XW4LZ3","account_id":"AC3F9D1B6E0A4C2","status":"delivered","error_code":null,"segments":1,"to":"+5215522222222","from":"+5215511111111","at":"2026-11-12T10:00:00Z"}';
const bodyUtf8 = '{"body":"Código: 123456 ñandú ✓"}';
const t = 1731312000;
const c = (name, o) => ({ name, secret, body, now: t + 10, tolerance: 300, ...o });
const vectors = [
  c('valid', { header: `t=${t},v1=${sign(secret, body, t)}`, valid: true }),
  c('valid utf8 body', { body: bodyUtf8, header: `t=${t},v1=${sign(secret, bodyUtf8, t)}`, valid: true }),
  c('valid with spaces after commas', { header: `t=${t}, v1=${sign(secret, body, t)}`, valid: true }),
  c('valid during rotation (new first, previous second)', { header: `t=${t},v1=${sign(secret, body, t)},v1=${sign(old, body, t)}`, valid: true }),
  c('valid during rotation (secret is the previous one)', { header: `t=${t},v1=${sign(old, body, t)},v1=${sign(secret, body, t)}`, valid: true }),
  c('valid unknown extra fields are ignored', { header: `t=${t},v0=abcd,v1=${sign(secret, body, t)}`, valid: true }),
  c('valid at the edge of the tolerance', { now: t + 300, header: `t=${t},v1=${sign(secret, body, t)}`, valid: true }),
  c('valid tolerance in the future', { now: t - 299, header: `t=${t},v1=${sign(secret, body, t)}`, valid: true }),
  c('expired', { now: t + 301, header: `t=${t},v1=${sign(secret, body, t)}`, valid: false, reason: 'expired' }),
  c('too far in the future', { now: t - 301, header: `t=${t},v1=${sign(secret, body, t)}`, valid: false, reason: 'expired' }),
  c('wrong secret', { secret: 'whsec_other', header: `t=${t},v1=${sign(secret, body, t)}`, valid: false, reason: 'mismatch' }),
  c('tampered body', { body: body.replace('delivered', 'failed'), header: `t=${t},v1=${sign(secret, body, t)}`, valid: false, reason: 'mismatch' }),
  c('re-serialized body (extra space)', { body: body.replace('{"schema"', '{ "schema"'), header: `t=${t},v1=${sign(secret, body, t)}`, valid: false, reason: 'mismatch' }),
  c('timestamp does not match signed one', { header: `t=${t + 5},v1=${sign(secret, body, t)}`, valid: false, reason: 'mismatch' }),
  c('uppercase hex is accepted', { header: `t=${t},v1=${sign(secret, body, t).toUpperCase()}`, valid: true }),
  c('missing t', { header: `v1=${sign(secret, body, t)}`, valid: false, reason: 'malformed' }),
  c('missing v1', { header: `t=${t}`, valid: false, reason: 'malformed' }),
  c('non-numeric t', { header: `t=abc,v1=${sign(secret, body, t)}`, valid: false, reason: 'malformed' }),
  c('bad hex', { header: `t=${t},v1=zz`, valid: false, reason: 'malformed' }),
  c('garbage', { header: 'garbage', valid: false, reason: 'malformed' }),
  c('empty header', { header: '', valid: false, reason: 'malformed' }),
];
writeFileSync(new URL('./webhook-vectors.json', import.meta.url), JSON.stringify({
  description: 'Shared webhook signature test vectors for every SDK. `now` is the verifier clock (unix seconds), `tolerance` seconds. reason: expired | mismatch | malformed.',
  algorithm: 'X-Vinoc-Signature: t=<unix>,v1=<hex HMAC-SHA256(secret, "<t>.<raw body>")>; several v1 allowed (secret rotation); constant-time compare; |now-t| <= tolerance',
  vectors,
}, null, 2) + '\n');
console.log(vectors.length + ' vectors');
