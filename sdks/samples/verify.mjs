// Checks, from the mock's request log, that a language's flows sample made exactly the five expected calls.
// Usage (inside the mock container): node verify.mjs <lang>. Resets the log afterwards.
const lang = process.argv[2];
const get = (p, init) => fetch(`http://127.0.0.1:8080${p}`, init).then((r) => r.json());
const log = await get('/__log');
await get('/__reset');
const fail = (m) => { console.error(`sdk-samples ${lang}: FAIL ${m}\n${JSON.stringify(log, null, 1)}`); process.exit(1); };
const want = ['flow_create', 'flows_validate', 'flow_publish', 'flow_execution_start', 'executions_list'];
const got = log.map((e) => e.op);
if (JSON.stringify(got) !== JSON.stringify(want)) fail(`calls were ${JSON.stringify(got)}, want ${JSON.stringify(want)}`);
const [create, validate, publish, start, list] = log;
if (!create.body?.definition_yaml?.includes('name: bienvenida-sdk')) fail('create did not send the YAML definition');
if (!create.idem) fail('create has no Idempotency-Key');
if (!validate.body?.definition_yaml) fail('validate did not send the definition');
if (publish.body?.note !== 'SDK sample') fail('publish did not send the note');
if (!publish.idem) fail('publish has no Idempotency-Key');
if (start.idem !== 'sample-exec-1') fail(`execution start used the key ${start.idem}`);
if (start.body?.contact !== '+5215512345678') fail('execution start has the wrong contact');
if (!/^FL[0-9a-f]{32}/.test(list.query.flow ?? '')) fail('the list was not filtered by the flow id of the create answer');
for (const e of log) if (!e.ua.startsWith(`vinoc-omni-${lang}/`)) fail(`User-Agent ${e.ua}`);
console.log(`sdk-samples ${lang}: ok (${got.join(' > ')})`);
