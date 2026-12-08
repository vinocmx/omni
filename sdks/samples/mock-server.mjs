// Mock Omni API for the SDK samples (`make sdks-samples`). It is built from openapi/omni-public.json, so it can only answer
// operations the public spec has and it answers with a schema-valid body: a renamed route or a changed required field fails
// the samples instead of drifting. It checks what a real call must carry (Basic auth, Idempotency-Key on creating POSTs, a JSON
// body with the required fields) and records every request on GET /__log (POST /__reset clears it).
import { createServer } from 'node:http';
import { readFileSync } from 'node:fs';

const spec = JSON.parse(readFileSync(process.argv[2] ?? '/spec/omni-public.json', 'utf8'));
const port = Number(process.argv[3] ?? 8080);
const base = new URL(spec.servers[0].url).pathname.replace(/\/$/, '');

const ref = (s) => (s && s.$ref ? ref(s.$ref.split('/').slice(1).reduce((o, k) => o[k], spec)) : s);
const hex = (n) => 'a1b2c3d4e5f60718293a4b5c6d7e8f90'.repeat(2).slice(0, n);

function synth(s, depth = 0) {
  s = ref(s);
  if (!s || depth > 6) return null;
  if (s.example !== undefined) return s.example;
  if (s.oneOf || s.anyOf) return synth((s.oneOf ?? s.anyOf).find((x) => ref(x)?.type !== 'null' && x.type !== 'null'), depth + 1);
  if (s.enum) return s.enum[0];
  if (s.const !== undefined) return s.const;
  const t = Array.isArray(s.type) ? s.type.find((x) => x !== 'null') : s.type;
  switch (t) {
    case 'object': {
      const o = {};
      for (const k of s.required ?? []) o[k] = synth(s.properties?.[k], depth + 1);
      return o;
    }
    case 'array': return [synth(s.items, depth + 1)];
    case 'integer': case 'number': return s.minimum ?? 1;
    case 'boolean': return true;
    case 'string': return s.format === 'date-time' ? '2026-11-29T18:00:00Z' : 'x';
    default: return {};
  }
}

const routes = [];
for (const [p, item] of Object.entries(spec.paths)) {
  const re = new RegExp('^' + base + p.replace(/[.*+?^$()|[\]\\]/g, '\\$&').replace(/\\?\{[^}]+\\?\}/g, '[^/]+') + '$');
  for (const [m, op] of Object.entries(item)) {
    if (!['get', 'post', 'put', 'patch', 'delete'].includes(m)) continue;
    routes.push({ method: m.toUpperCase(), re, op, path: p });
  }
}

const merge = (a, b) => (Array.isArray(a) && Array.isArray(b) ? b.map((x) => merge(a[0], x)) : a && b && typeof a === 'object' && typeof b === 'object' && !Array.isArray(b) ? Object.fromEntries([...new Set([...Object.keys(a), ...Object.keys(b)])].map((k) => [k, k in b ? merge(a[k], b[k]) : a[k]])) : b);
let log = [];
const FL = 'FL' + hex(32), FX = 'FX' + hex(32);
const overrides = {
  flow_create: (b) => ({ id: FL, name: b.name ?? /^name:\s*(\S+)/m.exec(b.definition_yaml ?? '')?.[1] ?? 'flow', status: 'draft_only' }),
  flows_validate: () => ({ valid: true, issues: [] }),
  flow_publish: () => ({ flow_id: FL, environment: 'production', changed: true, revision: { number: 1 }, validation: { valid: true, issues: [] } }),
  flow_execution_start: () => ({ id: FX, status: 'running' }),
  executions_list: () => ({ data: [{ id: FX, flow_id: FL, status: 'completed' }], next_cursor: null }),
};

createServer((req, res) => {
  const chunks = [];
  req.on('data', (c) => chunks.push(c));
  req.on('end', () => {
    const url = new URL(req.url, 'http://mock');
    const send = (status, body, extra = {}) => {
      res.writeHead(status, { 'content-type': 'application/json', ...extra });
      res.end(body === undefined ? '' : JSON.stringify(body));
    };
    if (url.pathname === '/__log') return send(200, log);
    if (url.pathname === '/__reset') { log = []; return send(200, {}); }
    if (url.pathname === '/__health') return send(200, { ok: true });
    const route = routes.find((r) => r.method === req.method && r.re.test(url.pathname));
    const raw = Buffer.concat(chunks).toString('utf8');
    const entry = { method: req.method, path: url.pathname.slice(base.length), op: route?.op.operationId ?? null, query: Object.fromEntries(url.searchParams), idem: req.headers['idempotency-key'] ?? null, body: null, ua: req.headers['user-agent'] ?? '' };
    log.push(entry);
    const fail = (status, code, message) => send(status, { error: { code, message } });
    if (!route) return fail(404, 'not_found', `no such operation: ${req.method} ${url.pathname}`);
    if (!/^(Basic|Bearer) \S+/.test(req.headers.authorization ?? '')) return fail(401, 'unauthorized', 'credentials missing');
    let body = {};
    if (raw) { try { body = JSON.parse(raw); entry.body = body; } catch { return fail(400, 'invalid_json', 'body is not JSON'); } }
    const reqSchema = ref(route.op.requestBody?.content?.['application/json']?.schema);
    for (const k of reqSchema?.required ?? []) if (body[k] === undefined) return fail(422, 'validation_error', `missing ${k}`);
    const needsKey = (route.op.parameters ?? []).some((p) => (ref(p).name ?? '').toLowerCase() === 'idempotency-key') && req.method === 'POST';
    if (needsKey && !entry.idem) return fail(400, 'idempotency_key_required', 'Idempotency-Key is required');
    const [status, def] = Object.entries(route.op.responses).find(([c]) => c.startsWith('2'));
    const schema = def.content?.['application/json']?.schema;
    if (!schema) return send(Number(status));
    // nosemgrep: unsafe-dynamic-method -- operationId comes from our own OpenAPI spec file and indexes the fixed `overrides` table above; this local mock never sees untrusted specs
    const out = merge(synth(schema), overrides[route.op.operationId]?.(body) ?? {});
    send(Number(status), out, entry.idem ? { 'idempotent-replayed': 'false' } : {});
  });
}).listen(port, '0.0.0.0', () => console.log(`mock listening on ${port}`));
