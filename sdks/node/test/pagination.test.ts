import { test } from 'node:test';
import assert from 'node:assert/strict';
import { paginate, paginatePages } from '../src/index.js';
import { startMock, testClient } from './helpers.js';

interface P { data: number[]; next_cursor: string | null }
const pages: Record<string, P> = {
  '': { data: [1, 2], next_cursor: 'c2' },
  c2: { data: [3, 4], next_cursor: 'c3' },
  c3: { data: [5], next_cursor: null },
};

test('paginate across 3 pages over HTTP (raw and generated)', async () => {
  const m = await startMock((r) => ({ json: pages[r.query.get('cursor') ?? '']! }));
  try {
    const { client } = testClient(m);
    const items: number[] = [];
    for await (const x of paginate<number, P>((cursor) => client.raw('GET', '/list', { query: { limit: 2, cursor } }))) items.push(x);
    assert.deepEqual(items, [1, 2, 3, 4, 5]);
    assert.equal(m.requests.length, 3);
    assert.equal(m.requests[0]!.query.get('cursor'), null);
    assert.equal(m.requests[2]!.query.get('cursor'), 'c3');

    const viaGenerated: unknown[] = [];
    for await (const x of paginate((cursor) => client.numbers.numbersList({ ac: 'AC1', limit: 2, cursor }))) viaGenerated.push(x);
    assert.equal(viaGenerated.length, 5);
  } finally { await m.close(); }
});

test('maxItems stops early and is lazy', async () => {
  let calls = 0;
  const call = async (c?: string) => { calls++; return pages[c ?? '']!; };
  const got: number[] = [];
  for await (const x of paginate<number, P>(call, { maxItems: 3 })) got.push(x);
  assert.deepEqual(got, [1, 2, 3]);
  assert.equal(calls, 2);
});

test('pages() yields whole pages; startCursor respected', async () => {
  const seen: number[][] = [];
  for await (const p of paginatePages<number, P>(async (c) => pages[c ?? '']!, { cursor: 'c2' })) seen.push(p.data);
  assert.deepEqual(seen, [[3, 4], [5]]);
});

test('a repeated cursor never loops; camelCase nextCursor works', async () => {
  let calls = 0;
  const loop = async () => { calls++; return { data: [calls], nextCursor: 'same' }; };
  const got: number[] = [];
  for await (const x of paginate<number>(loop)) got.push(x);
  assert.deepEqual(got, [1, 2]);
  assert.equal(calls, 2);
  const empty: number[] = [];
  for await (const x of paginate<number>(async () => ({ data: [], next_cursor: '' }))) empty.push(x);
  assert.deepEqual(empty, []);
});
