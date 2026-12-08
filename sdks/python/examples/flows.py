"""Omni Cauce flows: create, validate, publish, execute and list executions."""

from vinoc_omni import ExecutionStartBody, FlowCreateBody, FlowDefinitionBody, FlowPublishBody, VinocClient

client = VinocClient()  # VINOC_KEY_SID / VINOC_KEY_SECRET / VINOC_COMPANY_ID from the environment
ac = client.company_id

definition_yaml = """schema: cauce/v1
name: bienvenida-sdk
description: Created by an SDK sample
triggers:
  - {type: api}
start: fin
steps:
  - {id: fin, type: flow.end}
"""

# 1. Create the draft. Creating never publishes.
flow = client.flows.flow_create(ac=ac, flow_create_body=FlowCreateBody(definition_yaml=definition_yaml))

# 2. Validate (saves nothing). Every issue has a JSON pointer, a stable code and a message.
check = client.flows.flows_validate(ac=ac, flow_definition_body=FlowDefinitionBody(definition_yaml=definition_yaml))
if not check.valid:
    raise SystemExit(f"invalid definition: {check.issues}")

# 3. Publish the draft to production as a new revision.
published = client.flows.flow_publish(ac=ac, fl=flow.id, flow_publish_body=FlowPublishBody(note="SDK sample"))
print(f"published revision {published.revision.number} to {published.environment}")

# 4. Start an execution. The Idempotency-Key makes a retry return the same execution.
run = client.flows.flow_execution_start(
    ac=ac,
    fl=flow.id,
    execution_start_body=ExecutionStartBody(contact="+5215512345678"),
    idempotency_key="sample-exec-1",
)

# 5. List the executions of the flow, newest first.
page = client.flows.executions_list(ac=ac, flow=flow.id, limit=10)
print(f"flows sample ok: {run.id} is {run.status}; {len(page.data)} execution(s) listed")
