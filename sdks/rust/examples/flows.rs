//! Creates, validates, publishes and runs an Omni Cauce flow, then lists its executions.
//!
//!     VINOC_KEY_SID=SK... VINOC_KEY_SECRET=... VINOC_COMPANY_ID=AC... cargo run --example flows

use vinoc_omni::apis::flows_api::{
    self, ExecutionsListParams, FlowCreateParams, FlowExecutionStartParams, FlowPublishParams,
    FlowsValidateParams,
};
use vinoc_omni::models::{ExecutionStartBody, FlowCreateBody, FlowDefinitionBody, FlowPublishBody};
use vinoc_omni::{Client, Error};

const DEFINITION_YAML: &str = "schema: cauce/v1
name: bienvenida-sdk
description: Created by an SDK sample
triggers:
  - {type: api}
start: fin
steps:
  - {id: fin, type: flow.end}
";

#[tokio::main]
async fn main() -> Result<(), Error> {
    let client = Client::from_env()?; // credentials and company from the environment
    let cfg = client.config();
    let ac = client
        .company_id()
        .ok_or_else(|| Error::Config("VINOC_COMPANY_ID is not set".into()))?
        .to_string();

    // 1. Create the draft. Creating never publishes; the SDK adds an Idempotency-Key and reuses it on retries.
    let mut create = FlowCreateBody::new();
    create.definition_yaml = Some(Some(DEFINITION_YAML.to_string()));
    let flow = flows_api::flow_create(
        cfg,
        FlowCreateParams {
            ac: ac.clone(),
            flow_create_body: create,
            idempotency_key: None,
        },
    )
    .await?;

    // 2. Validate (saves nothing). Every issue has a JSON pointer, a stable code and a message.
    let mut def = FlowDefinitionBody::new();
    def.definition_yaml = Some(Some(DEFINITION_YAML.to_string()));
    let check = flows_api::flows_validate(
        cfg,
        FlowsValidateParams {
            ac: ac.clone(),
            flow_definition_body: def,
        },
    )
    .await?;
    if !check.valid {
        return Err(Error::Decode(format!(
            "invalid definition: {:?}",
            check.issues
        )));
    }

    // 3. Publish the draft to production as a new revision.
    let mut note = FlowPublishBody::new();
    note.note = Some(Some("SDK sample".to_string()));
    let published = flows_api::flow_publish(
        cfg,
        FlowPublishParams {
            ac: ac.clone(),
            fl: flow.id.clone(),
            idempotency_key: None,
            if_match: None,
            flow_publish_body: Some(note),
        },
    )
    .await?;
    println!(
        "published revision {} to {}",
        published.revision.number, published.environment
    );

    // 4. Start an execution. The Idempotency-Key makes a retry return the same execution.
    let run = flows_api::flow_execution_start(
        cfg,
        FlowExecutionStartParams {
            ac: ac.clone(),
            fl: flow.id.clone(),
            execution_start_body: ExecutionStartBody::new("+5215512345678".into()),
            idempotency_key: Some("sample-exec-1".into()),
        },
    )
    .await?;

    // 5. List the executions of the flow, newest first.
    let page = flows_api::executions_list(
        cfg,
        ExecutionsListParams {
            ac,
            flow: Some(flow.id.clone()),
            status: None,
            environment: None,
            parent: None,
            root: None,
            cursor: None,
            limit: Some(10),
        },
    )
    .await?;
    println!(
        "flows sample ok: {} is {}; {} execution(s) listed",
        run.id,
        run.status,
        page.data.len()
    );
    Ok(())
}
