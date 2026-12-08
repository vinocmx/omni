import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as sdk from '../src/index.js';
import { startMock, testClient, conformance } from './helpers.js';

interface Case {
  status: number;
  headers?: Record<string, string>;
  body?: unknown;
  raw_body?: string;
  class: string;
  code: string;
  top_up?: unknown;
  fields?: unknown;
  retry_after?: number;
}

for (const c of conformance<{ cases: Case[] }>('errors.json').cases) {
  test(`error mapping: ${c.status} ${c.code} -> ${c.class}`, async () => {
    const m = await startMock(() =>
      c.raw_body !== undefined
        ? { status: c.status, headers: c.headers, raw: c.raw_body }
        : { status: c.status, headers: { ...c.headers, 'x-request-id': 'req_abc' }, json: c.body },
    );
    try {
      const { client } = testClient(m, { maxRetries: 0 });
      await assert.rejects(client.raw('GET', '/x'), (e: unknown) => {
        const Cls = (sdk as unknown as Record<string, new (...a: never[]) => unknown>)[c.class]!;
        assert.ok(Cls, `class ${c.class} exported`);
        assert.ok(e instanceof Cls, `expected ${c.class}, got ${(e as Error).constructor.name}`);
        assert.ok(e instanceof sdk.ApiError && e instanceof sdk.VinocError);
        assert.equal(e.status, c.status);
        assert.equal(e.code, c.code);
        if (c.raw_body === undefined) assert.equal(e.requestId, 'req_abc');
        if (c.retry_after !== undefined) assert.equal(e.retryAfter, c.retry_after);
        if (c.top_up !== undefined) assert.deepEqual((e as sdk.InsufficientBalanceError).topUp, c.top_up);
        if (c.fields !== undefined) assert.deepEqual((e as sdk.ValidationError).fields, c.fields);
        assert.ok(!String(e).toLowerCase().includes('authorization'));
        return true;
      });
    } finally { await m.close(); }
  });
}

test('non-envelope body: message is the truncated body (<= 200 chars)', async () => {
  const m = await startMock(() => ({ status: 502, raw: 'x'.repeat(500) }));
  try {
    const { client } = testClient(m, { maxRetries: 0 });
    await assert.rejects(client.raw('GET', '/x'), (e: unknown) => e instanceof sdk.ServerError && e.message.length === 200 && e.code === 'http_502');
  } finally { await m.close(); }
});
