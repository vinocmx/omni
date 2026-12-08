import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Webhook, WebhookSignatureError } from '../src/index.js';
import { conformance } from './helpers.js';

interface Vec { name: string; secret: string; body: string; now: number; tolerance: number; header: string; valid: boolean; reason?: string }
const { vectors } = conformance<{ vectors: Vec[] }>('webhook-vectors.json');

for (const v of vectors) {
  test(`webhook vector: ${v.name}`, () => {
    const opts = { now: v.now, tolerance: v.tolerance };
    assert.equal(Webhook.isValid(v.secret, v.body, v.header, opts), v.valid);
    assert.equal(Webhook.isValid(v.secret, Buffer.from(v.body, 'utf8'), v.header, opts), v.valid);
    if (v.valid) {
      Webhook.verify(v.secret, v.body, v.header, opts);
    } else {
      assert.throws(() => Webhook.verify(v.secret, v.body, v.header, opts), (e: unknown) => e instanceof WebhookSignatureError && e.reason === v.reason);
    }
  });
}

test('sign + verify round trip, constructEvent parses after verifying', () => {
  const body = '{"a":1,"n":"ñ"}';
  const h = Webhook.sign('k', body, 1000);
  assert.match(h, /^t=1000,v1=[0-9a-f]{64}$/);
  assert.deepEqual(Webhook.constructEvent('k', body, h, { now: 1100 }), { a: 1, n: 'ñ' });
  assert.throws(() => Webhook.constructEvent('k', body, h, { now: 5000 }), WebhookSignatureError);
  assert.throws(() => Webhook.constructEvent('other', body, h, { now: 1100 }), { reason: 'mismatch' });
});

test('default tolerance is 300 s and uses the system clock', () => {
  const now = Math.floor(Date.now() / 1000);
  assert.ok(Webhook.isValid('k', 'b', Webhook.sign('k', 'b', now - 299)));
  assert.ok(!Webhook.isValid('k', 'b', Webhook.sign('k', 'b', now - 400)));
});
