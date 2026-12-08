// Omni Cauce flows: create, validate, publish, execute and list executions.
// Run: VINOC_KEY_SID=SK... VINOC_KEY_SECRET=... VINOC_COMPANY_ID=AC... node --experimental-strip-types examples/flows.ts
import { VinocClient } from '@vinoc/omni';

const client = new VinocClient(); // credentials and company from the environment
const ac = client.companyId;
if (!ac) throw new Error('set VINOC_COMPANY_ID');

const definitionYaml = `schema: cauce/v1
name: bienvenida-sdk
description: Created by an SDK sample
triggers:
  - {type: api}
start: fin
steps:
  - {id: fin, type: flow.end}
`;

// 1. Create the draft. Creating never publishes.
const flow = await client.flows.flowCreate({ ac, flowCreateBody: { definitionYaml } });

// 2. Validate (saves nothing). Every issue has a JSON pointer, a stable code and a message.
const check = await client.flows.flowsValidate({ ac, flowDefinitionBody: { definitionYaml } });
if (!check.valid) throw new Error(`invalid definition: ${JSON.stringify(check.issues)}`);

// 3. Publish the draft to production as a new revision.
const published = await client.flows.flowPublish({ ac, fl: flow.id, flowPublishBody: { note: 'SDK sample' } });
console.log(`published revision ${published.revision.number} to ${published.environment}`);

// 4. Start an execution. The Idempotency-Key makes a retry return the same execution.
const run = await client.flows.flowExecutionStart({
  ac,
  fl: flow.id,
  idempotencyKey: 'sample-exec-1',
  executionStartBody: { contact: '+5215512345678' },
});

// 5. List the executions of the flow, newest first.
const page = await client.flows.executionsList({ ac, flow: flow.id, limit: 10 });
console.log(`flows sample ok: ${run.id} is ${run.status}; ${page.data.length} execution(s) listed`);
