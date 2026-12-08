import { test } from 'node:test';
import assert from 'node:assert/strict';
import { VinocTimeoutError, waitForMessage, waitForCode, type InboundMessage } from '../src/index.js';
import { startMock, testClient } from './helpers.js';

const WAIT = '/api/v1/companies/AC1/numbers/%2B5215500000000/messages:wait';

function fakeClock() {
  let t = 1_000_000;
  return { now: () => t, advance: (ms: number) => { t += ms; } };
}

test('long poll loops over timed_out until a message arrives', async () => {
  const clock = fakeClock();
  const m = await startMock((_r, n) => (n < 3 ? { json: { timed_out: true, data: null } } : { json: { timed_out: false, data: { id: 'MO1', body: 'Code 481516' } } }));
  try {
    const { client } = testClient(m, { now: clock.now });
    const msg = await client.waitForMessage('AC1', '+5215500000000', { since: 'MO0', timeout: 120_000 });
    assert.equal(msg.id, 'MO1');
    assert.equal(m.requests.length, 4);
    assert.equal(m.requests[0]!.path, WAIT);
    assert.equal(m.requests[0]!.query.get('since'), 'MO0');
    assert.equal(m.requests[0]!.query.get('timeout'), '25');
  } finally { await m.close(); }
});

test('overall timeout raises VinocTimeoutError and shrinks the last poll', async () => {
  const clock = fakeClock();
  const m = await startMock(() => { clock.advance(25_000); return { json: { timed_out: true, data: null } }; });
  try {
    const { client } = testClient(m, { now: clock.now });
    await assert.rejects(client.waitForMessage('AC1', '+5215500000000', { timeout: 60_000 }), VinocTimeoutError);
    assert.deepEqual(m.requests.map((r) => r.query.get('timeout')), ['25', '25', '10']);
  } finally { await m.close(); }
});

test('match filter continues from the non-matching message id', async () => {
  const msgs: InboundMessage[] = [{ id: 'MO1', body: 'promo' }, { id: 'MO2', body: 'ad' }, { id: 'MO3', body: 'Your code is 9988' }];
  const m = await startMock((r) => {
    const since = r.query.get('since');
    const idx = since === null ? 0 : msgs.findIndex((x) => x.id === since) + 1;
    return { json: { timed_out: false, data: msgs[idx] } };
  });
  try {
    const { client } = testClient(m);
    const msg = await client.waitForMessage('AC1', '+5215500000000', { match: /code is \d+/ });
    assert.equal(msg.id, 'MO3');
    assert.deepEqual(m.requests.map((r) => r.query.get('since')), [null, 'MO1', 'MO2']);
    const second = await waitForMessage(client, 'AC1', '+5215500000000', { match: (x) => x.body === 'ad' });
    assert.equal(second.id, 'MO2');
  } finally { await m.close(); }
});

test('waitForCode: otp_candidates first, regex fallback, skips code-less messages', async () => {
  const replies = [
    { id: 'A', body: 'hello' },
    { id: 'B', body: 'Codigo 123456 gracias', otp_candidates: ['123456'] },
  ];
  const m = await startMock((_r, n) => ({ json: { timed_out: false, data: replies[n] } }));
  try {
    const { client } = testClient(m);
    assert.equal(await client.waitForCode('AC1', '+5215500000000'), '123456');
    assert.equal(m.requests[1]!.query.get('since'), 'A');
  } finally { await m.close(); }
  const m2 = await startMock(() => ({ json: { timed_out: false, data: { id: 'C', body: 'PIN: 77889900 ok' } } }));
  try {
    const { client } = testClient(m2);
    assert.equal(await waitForCode(client, 'AC1', '+5215500000000'), '77889900');
    assert.equal(await waitForCode(client, 'AC1', '+5215500000000', { pattern: /PIN: (\w+)/ }), 'PIN: 77889900');
  } finally { await m2.close(); }
});

test('the HTTP timeout of a poll exceeds pollTimeout (a slow poll is not cut off)', async () => {
  const m = await startMock(() => ({ json: { timed_out: false, data: { id: 'X', body: 'ok' } } }));
  try {
    const { client } = testClient(m, { timeout: 1 }); // a 1 ms default would fail any request
    const msg = await client.waitForMessage('AC1', '+5215500000000', { pollTimeout: 1 });
    assert.equal(msg.id, 'X');
  } finally { await m.close(); }
});
