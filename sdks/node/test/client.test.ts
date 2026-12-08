import { test } from 'node:test';
import assert from 'node:assert/strict';
import { inspect } from 'node:util';
import {
  VinocClient, VinocError, SDK_VERSION, DEFAULT_BASE_URL, MessagesApi, NumbersApi, BaseAPI, newIdempotencyKey,
  NotFoundError, ApiError, VinocTimeoutError, VinocConnectionError, ServerError, RateLimitError, type LogEvent,
} from '../src/index.js';
import * as gen from '../src/generated/index.js';
import { startMock, testClient, FAKE_SECRET, FAKE_SID, versionFile } from './helpers.js';

const ok = { json: { ok: true } };

test('basic auth header', async () => {
  const m = await startMock(() => ok);
  try {
    const { client } = testClient(m);
    await client.raw('GET', '/ping');
    const expected = 'Basic ' + Buffer.from(`${FAKE_SID}:${FAKE_SECRET}`).toString('base64');
    assert.equal(m.requests[0]!.headers.authorization, expected);
  } finally { await m.close(); }
});

test('bearer auth header', async () => {
  const m = await startMock(() => ok);
  try {
    const client = new VinocClient({ bearerToken: 'tok_fake', baseUrl: m.baseUrl });
    await client.raw('GET', '/ping');
    assert.equal(m.requests[0]!.headers.authorization, 'Bearer tok_fake');
  } finally { await m.close(); }
});

test('apiKey and bearerToken together, or neither, is an error', () => {
  const saved = { ...process.env };
  delete process.env.VINOC_KEY_SID; delete process.env.VINOC_KEY_SECRET;
  try {
    assert.throws(() => new VinocClient({ apiKey: { sid: 'a', secret: 'b' }, bearerToken: 'c' }), VinocError);
    assert.throws(() => new VinocClient({}), /missing credentials/);
  } finally { Object.assign(process.env, saved); }
});

test('environment fallback: key, base url and company id', async () => {
  const m = await startMock(() => ok);
  const saved = { ...process.env };
  process.env.VINOC_KEY_SID = 'SK_env'; process.env.VINOC_KEY_SECRET = 'env_secret';
  process.env.VINOC_BASE_URL = m.baseUrl + '///'; process.env.VINOC_COMPANY_ID = 'AC123';
  try {
    const client = new VinocClient();
    assert.equal(client.baseUrl, m.baseUrl);
    assert.equal(client.companyId, 'AC123');
    await client.raw('GET', '/ping');
    assert.equal(m.requests[0]!.headers.authorization, 'Basic ' + Buffer.from('SK_env:env_secret').toString('base64'));
  } finally {
    for (const k of ['VINOC_KEY_SID', 'VINOC_KEY_SECRET', 'VINOC_BASE_URL', 'VINOC_COMPANY_ID']) delete process.env[k];
    Object.assign(process.env, saved);
    await m.close();
  }
});

test('default base URL and trailing slash trimming', () => {
  assert.equal(DEFAULT_BASE_URL, 'https://omni.vinoc.mx/api/v1');
  assert.equal(new VinocClient({ bearerToken: 't' }).baseUrl, 'https://omni.vinoc.mx/api/v1');
  assert.equal(new VinocClient({ bearerToken: 't', baseUrl: 'http://h/api/v1//' }).baseUrl, 'http://h/api/v1');
});

test('SDK_VERSION equals sdks/VERSION and the User-Agent follows', async () => {
  assert.equal(SDK_VERSION, versionFile());
  const m = await startMock(() => ok);
  try {
    const { client } = testClient(m);
    await client.raw('GET', '/ping');
    assert.equal(m.requests[0]!.headers['user-agent'], `vinoc-omni-node/${versionFile()}`);
    const { client: c2 } = testClient(m, { userAgentSuffix: 'MyApp/1.2' });
    await c2.raw('GET', '/ping');
    assert.equal(m.requests[1]!.headers['user-agent'], `vinoc-omni-node/${versionFile()} MyApp/1.2`);
  } finally { await m.close(); }
});

test('generated operation round trip: send SMS (body + auto path, snake_case)', async () => {
  const m = await startMock(() => ({ status: 201, json: { id: 'SM1', status: 'queued', to: '+5215522222222' } }));
  try {
    const { client } = testClient(m);
    const key = newIdempotencyKey();
    await client.messages.messagesSend({
      ac: 'AC1', idempotencyKey: key, sendMessageBody: { to: '+5215522222222', body: 'Hola', statusCallback: 'https://x.test/cb' },
    });
    const r = m.requests[0]!;
    assert.equal(r.method, 'POST');
    assert.equal(r.path, '/api/v1/companies/AC1/messages');
    assert.equal(r.headers['content-type'], 'application/json');
    assert.equal(r.headers['idempotency-key'], key);
    assert.deepEqual(JSON.parse(r.body), { body: 'Hola', status_callback: 'https://x.test/cb', to: '+5215522222222' });
  } finally { await m.close(); }
});

test('generated operation round trip: list numbers (query)', async () => {
  const m = await startMock(() => ({ json: { data: [{ e164: '+5215500000000' }], next_cursor: null } }));
  try {
    const { client } = testClient(m);
    const page = await client.numbers.numbersList({ ac: 'AC1', limit: 5, cursor: 'abc def' });
    const r = m.requests[0]!;
    assert.equal(r.method, 'GET');
    assert.equal(r.path, '/api/v1/companies/AC1/numbers');
    assert.equal(r.query.get('limit'), '5');
    assert.equal(r.query.get('cursor'), 'abc def');
    assert.equal(r.headers['idempotency-key'], undefined);
    assert.equal((page as { data: unknown[] }).data.length, 1);
  } finally { await m.close(); }
});

test('every generated *Api class is reachable through client.api()', () => {
  const { client } = testClient({ baseUrl: 'http://127.0.0.1:1' });
  const apis = Object.entries(gen).filter(([k, v]) => k.endsWith('Api') && typeof v === 'function' && v.prototype instanceof BaseAPI);
  assert.ok(apis.length >= 20);
  for (const [name, ctor] of apis) {
    const inst = client.api(ctor as new (c: gen.Configuration) => BaseAPI);
    assert.ok(inst instanceof (ctor as typeof BaseAPI), name);
    assert.equal(client.api(ctor as new (c: gen.Configuration) => BaseAPI), inst, 'cached');
  }
  assert.ok(client.messages instanceof MessagesApi);
  assert.ok(client.numbers instanceof NumbersApi);
});

test('errors from generated calls are typed (not FetchError / ResponseError)', async () => {
  const m = await startMock(() => ({ status: 404, json: { error: { code: 'not_found', message: 'No such resource.' } }, headers: { 'x-request-id': 'req_9' } }));
  try {
    const { client } = testClient(m);
    await assert.rejects(client.numbers.numberGet({ ac: 'AC1', pn: '+5215500000000' }), (e: unknown) => {
      assert.ok(e instanceof NotFoundError);
      assert.ok(e instanceof ApiError);
      assert.equal(e.requestId, 'req_9');
      assert.equal(e.status, 404);
      assert.equal(e.code, 'not_found');
      return true;
    });
  } finally { await m.close(); }
});

test('request timeout raises VinocTimeoutError', async () => {
  const m = await startMock(() => ({ hang: true }));
  try {
    const { client } = testClient(m, { timeout: 60, maxRetries: 0 });
    await assert.rejects(client.raw('GET', '/slow'), VinocTimeoutError);
  } finally { await m.close(); }
});

test('connection error raises VinocConnectionError and GET is retried', async () => {
  const m = await startMock(() => ({ drop: true }));
  try {
    const { client, delays } = testClient(m, { maxRetries: 2 });
    await assert.rejects(client.raw('GET', '/x'), VinocConnectionError);
    assert.equal(m.requests.length, 3);
    assert.deepEqual(delays, [250, 500]);
  } finally { await m.close(); }
});

test('no retry of a keyless POST on a network error either', async () => {
  const m = await startMock(() => ({ drop: true }));
  try {
    const { client, delays } = testClient(m, { autoIdempotencyKey: false });
    await assert.rejects(client.raw('POST', '/x', { body: {} }), VinocConnectionError);
    assert.equal(m.requests.length, 1);
    assert.deepEqual(delays, []);
  } finally { await m.close(); }
});

test('secrets never appear in toString / inspect / JSON / logger events', async () => {
  const m = await startMock(() => ok);
  try {
    const events: LogEvent[] = [];
    const { client } = testClient(m, { logger: (e) => events.push(e) });
    await client.raw('POST', '/x', { body: { password: 'pw_in_body' } });
    const dump = [String(client), inspect(client, { depth: 5, showHidden: true }), JSON.stringify(client), JSON.stringify(events), `${client}`].join('\n');
    const basic = Buffer.from(`${FAKE_SID}:${FAKE_SECRET}`).toString('base64');
    for (const s of [FAKE_SECRET, basic, 'pw_in_body']) assert.ok(!dump.includes(s), `leaked ${s}`);
    assert.ok(client.toString().includes('***'));
    assert.equal(events[0]!.headers!.authorization, '***');
    assert.ok(events.some((e) => e.type === 'response' && e.status === 200));
    const bearer = new VinocClient({ bearerToken: 'tok_super_secret' });
    assert.ok(!inspect(bearer, { depth: 5, showHidden: true }).includes('tok_super_secret'));
    assert.ok(!String(bearer).includes('tok_super_secret'));
  } finally { await m.close(); }
});

test('logger sees retry events', async () => {
  const m = await startMock((_r, n) => (n === 0 ? { status: 503, json: { error: { code: 'x', message: 'y' } } } : ok));
  try {
    const events: LogEvent[] = [];
    const { client } = testClient(m, { logger: (e) => events.push(e) });
    await client.raw('GET', '/x');
    assert.deepEqual(events.map((e) => e.type), ['request', 'response', 'retry', 'request', 'response']);
  } finally { await m.close(); }
});

test('maxRetries 0 disables retries; exhausted retries map to typed errors', async () => {
  const m = await startMock(() => ({ status: 503, json: { error: { code: 'upstream_unavailable', message: 'later' } } }));
  try {
    const a = testClient(m, { maxRetries: 0 });
    await assert.rejects(a.client.raw('GET', '/x'), ServerError);
    assert.equal(m.requests.length, 1);
    const b = testClient(m, { maxRetries: 3 });
    await assert.rejects(b.client.raw('GET', '/x'), ServerError);
    assert.equal(m.requests.length, 5);
    assert.deepEqual(b.delays, [250, 500, 1000]);
  } finally { await m.close(); }
});

test('rate limit exhausted raises RateLimitError with retryAfter', async () => {
  const m = await startMock(() => ({ status: 429, headers: { 'retry-after': '2' }, json: { error: { code: 'rate_limited', message: 'slow' } } }));
  try {
    const { client } = testClient(m, { maxRetries: 1 });
    await assert.rejects(client.raw('GET', '/x'), (e: unknown) => e instanceof RateLimitError && e.retryAfter === 2);
  } finally { await m.close(); }
});

test('Omni Clave: generated check call, auto Idempotency-Key, and the tag getters (verify is an alias of clave)', async () => {
  const m = await startMock(() => ({
    json: { id: 'VR1', status: 'approved', valid: true, verification_status: 'approved', attempts_left: 4 },
  }));
  try {
    const { client } = testClient(m);
    assert.equal(client.verify.constructor, client.clave.constructor);
    for (const g of [client.calls, client.flows, client.masking, client.shortLinks, client.oauth]) assert.ok(g);
    const res = await client.clave.verificationCheck({ ac: 'AC1', id: 'VR1', verificationCheckBody: { code: '123456' } });
    assert.equal(res.valid, true);
    assert.equal(res.attemptsLeft, 4);
    const r = m.requests[0]!;
    assert.equal(r.method, 'POST');
    assert.equal(r.path, '/api/v1/companies/AC1/verifications/VR1:check');
    assert.deepEqual(JSON.parse(r.body), { code: '123456' });
    assert.match(String(r.headers['idempotency-key'] ?? ''), /^[A-Za-z0-9\-_.:]{8,128}$/);
  } finally { await m.close(); }
});
