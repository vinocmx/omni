import { test } from 'node:test';
import assert from 'node:assert/strict';
import { startMock, testClient } from './helpers.js';
import { newIdempotencyKey } from '../src/index.js';
import { parseRetryAfterMs, retryDelayMs, mayRetry } from '../src/retry.js';

const ok = { json: { ok: true } };
const err = (status: number, headers: Record<string, string> = {}) => ({
  status, headers, json: { error: { code: 'x', message: 'y' } },
});

test('429 is retried honouring Retry-After (seconds)', async () => {
  const m = await startMock((_r, n) => (n === 0 ? err(429, { 'retry-after': '3' }) : ok));
  try {
    const { client, delays } = testClient(m);
    assert.deepEqual(await client.raw('GET', '/x'), { ok: true });
    assert.equal(m.requests.length, 2);
    assert.deepEqual(delays, [3000]);
  } finally { await m.close(); }
});

test('Retry-After is capped at maxRetryDelay', async () => {
  const m = await startMock((_r, n) => (n === 0 ? err(429, { 'retry-after': '600' }) : ok));
  try {
    const { client, delays } = testClient(m, { maxRetryDelay: 5000 });
    await client.raw('GET', '/x');
    assert.deepEqual(delays, [5000]);
  } finally { await m.close(); }
});

test('Retry-After as an HTTP date', () => {
  const now = Date.parse('2026-01-01T00:00:00Z');
  assert.equal(parseRetryAfterMs('Thu, 01 Jan 2026 00:00:10 GMT', now), 10_000);
  assert.equal(parseRetryAfterMs('Wed, 31 Dec 2025 23:00:00 GMT', now), 0);
  assert.equal(parseRetryAfterMs('garbage', now), undefined);
  assert.equal(parseRetryAfterMs(null, now), undefined);
});

test('full-jitter backoff formula', () => {
  const r = (a: number, rnd: number, max = 30_000) => retryDelayMs({ attempt: a, maxRetryDelayMs: max, random: () => rnd });
  assert.equal(r(0, 0), 0);
  assert.equal(r(0, 0.999), 499);
  assert.equal(r(3, 0.5), 2000);
  assert.equal(r(10, 0.5, 30_000), 15_000);
});

test('retry policy table', () => {
  assert.ok(mayRetry('POST', false, 429));
  assert.ok(!mayRetry('POST', false, 500));
  assert.ok(mayRetry('POST', true, 500));
  assert.ok(mayRetry('GET', false, 502));
  assert.ok(mayRetry('DELETE', false, undefined));
  assert.ok(!mayRetry('PATCH', false, undefined));
  assert.ok(!mayRetry('GET', false, 404));
  assert.ok(!mayRetry('GET', true, 400));
});

test('503 then success on GET', async () => {
  const m = await startMock((_r, n) => (n < 2 ? err(503) : ok));
  try {
    const { client, delays } = testClient(m);
    assert.deepEqual(await client.raw('GET', '/x'), { ok: true });
    assert.equal(m.requests.length, 3);
    assert.deepEqual(delays, [250, 500]);
  } finally { await m.close(); }
});

test('keyless POST is not retried on 500 (autoIdempotencyKey off)', async () => {
  const m = await startMock(() => err(500));
  try {
    const { client, delays } = testClient(m, { autoIdempotencyKey: false });
    await assert.rejects(client.raw('POST', '/x', { body: { a: 1 } }), { name: 'ServerError' });
    assert.equal(m.requests.length, 1);
    assert.deepEqual(delays, []);
    assert.equal(m.requests[0]!.headers['idempotency-key'], undefined);
  } finally { await m.close(); }
});

test('keyless POST IS retried on 429', async () => {
  const m = await startMock((_r, n) => (n === 0 ? err(429) : ok));
  try {
    const { client } = testClient(m, { autoIdempotencyKey: false });
    await client.raw('POST', '/x', { body: {} });
    assert.equal(m.requests.length, 2);
  } finally { await m.close(); }
});

test('auto idempotency key: present, stable across retries, fresh per call', async () => {
  const m = await startMock((_r, n) => (n < 2 ? err(500) : ok));
  try {
    const { client } = testClient(m);
    await client.raw('POST', '/x', { body: { a: 1 } });
    assert.equal(m.requests.length, 3);
    const keys = m.requests.map((r) => r.headers['idempotency-key']);
    assert.match(String(keys[0]), /^[A-Za-z0-9\-_.:]{8,128}$/);
    assert.equal(new Set(keys).size, 1);
    assert.deepEqual(m.requests.map((r) => r.body), Array(3).fill('{"a":1}'));
    await client.raw('POST', '/x', { body: {} });
    assert.notEqual(m.requests[3]!.headers['idempotency-key'], keys[0]);
  } finally { await m.close(); }
});

test('user-supplied idempotency key wins (raw header and generated parameter)', async () => {
  const m = await startMock(() => ok);
  try {
    const { client } = testClient(m);
    await client.raw('POST', '/x', { body: {}, headers: { 'idempotency-key': 'mine-12345678' } });
    assert.equal(m.requests[0]!.headers['idempotency-key'], 'mine-12345678');
    await client.numbers.numbersPurchase({ ac: 'AC1', idempotencyKey: 'purchase-key-0001', purchaseBody: { e164: '+5215500000000' } });
    assert.equal(m.requests[1]!.headers['idempotency-key'], 'purchase-key-0001');
    assert.equal(m.requests[1]!.path, '/api/v1/companies/AC1/numbers');
  } finally { await m.close(); }
});

test('a generated POST with a key is retried on 500 with the same key', async () => {
  const m = await startMock((_r, n) => (n === 0 ? err(500) : { status: 201, json: { id: 'SM1' } }));
  try {
    const { client } = testClient(m);
    await client.messages.messagesSend({ ac: 'AC1', idempotencyKey: newIdempotencyKey(), sendMessageBody: { to: '+52155', body: 'x' } });
    assert.equal(m.requests.length, 2);
    assert.equal(m.requests[0]!.headers['idempotency-key'], m.requests[1]!.headers['idempotency-key']);
  } finally { await m.close(); }
});

test('GET never carries an idempotency key; autoIdempotencyKey=false adds none', async () => {
  const m = await startMock(() => ok);
  try {
    const { client } = testClient(m, { autoIdempotencyKey: false });
    await client.raw('GET', '/x');
    await client.raw('POST', '/x', { body: {} });
    assert.equal(m.requests[0]!.headers['idempotency-key'], undefined);
    assert.equal(m.requests[1]!.headers['idempotency-key'], undefined);
    const b = testClient(m);
    await b.client.raw('GET', '/x');
    assert.equal(m.requests[2]!.headers['idempotency-key'], undefined);
  } finally { await m.close(); }
});

test('newIdempotencyKey is a UUID v4 within the API rules', () => {
  const k = newIdempotencyKey();
  assert.match(k, /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
  assert.notEqual(k, newIdempotencyKey());
});

test('generated POST without idempotencyKey gets a stable auto key across retries', async () => {
  const m = await startMock((_r, n) => (n === 0 ? err(503) : { status: 201, json: { id: 'SM1' } }));
  try {
    const { client } = testClient(m);
    await client.messages.messagesSend({ ac: 'AC1', sendMessageBody: { to: '+52155', body: 'x' } });
    assert.equal(m.requests.length, 2);
    const k = m.requests[0]!.headers['idempotency-key'];
    assert.ok(k);
    assert.equal(m.requests[1]!.headers['idempotency-key'], k);
  } finally { await m.close(); }
});
