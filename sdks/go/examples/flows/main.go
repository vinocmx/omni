// Command flows creates, validates, publishes and runs an Omni Cauce flow, then lists its executions.
//
//	VINOC_KEY_SID=SK... VINOC_KEY_SECRET=... VINOC_COMPANY_ID=AC... go run ./examples/flows
package main

import (
	"context"
	"fmt"
	"log"

	omni "github.com/vinocmx/omni/sdks/go"
	"github.com/vinocmx/omni/sdks/go/generated"
)

const definitionYaml = `schema: cauce/v1
name: bienvenida-sdk
description: Created by an SDK sample
triggers:
  - {type: api}
start: fin
steps:
  - {id: fin, type: flow.end}
`

func main() {
	ctx := context.Background()
	client, err := omni.NewClient() // credentials and company from the environment
	if err != nil {
		log.Fatal(err)
	}
	flows := client.API.FlowsAPI

	// 1. Create the draft. Creating never publishes.
	create := generated.NewFlowCreateBody()
	create.SetDefinitionYaml(definitionYaml)
	flow, resp, err := flows.FlowCreate(ctx, client.CompanyID).FlowCreateBody(*create).Execute()
	if err = omni.AsError(err, resp); err != nil {
		log.Fatal(err)
	}

	// 2. Validate (saves nothing). Every issue has a JSON pointer, a stable code and a message.
	def := generated.NewFlowDefinitionBody()
	def.SetDefinitionYaml(definitionYaml)
	check, resp, err := flows.FlowsValidate(ctx, client.CompanyID).FlowDefinitionBody(*def).Execute()
	if err = omni.AsError(err, resp); err != nil {
		log.Fatal(err)
	}
	if !check.Valid {
		log.Fatalf("invalid definition: %v", check.Issues)
	}

	// 3. Publish the draft to production as a new revision.
	pub := generated.NewFlowPublishBody()
	pub.SetNote("SDK sample")
	published, resp, err := flows.FlowPublish(ctx, client.CompanyID, flow.Id).FlowPublishBody(*pub).Execute()
	if err = omni.AsError(err, resp); err != nil {
		log.Fatal(err)
	}
	fmt.Printf("published revision %d to %s\n", published.Revision.Number, published.Environment)

	// 4. Start an execution. The Idempotency-Key makes a retry return the same execution.
	start := generated.NewExecutionStartBody("+5215512345678")
	run, resp, err := flows.FlowExecutionStart(ctx, client.CompanyID, flow.Id).ExecutionStartBody(*start).IdempotencyKey("sample-exec-1").Execute()
	if err = omni.AsError(err, resp); err != nil {
		log.Fatal(err)
	}

	// 5. List the executions of the flow, newest first.
	page, resp, err := flows.ExecutionsList(ctx, client.CompanyID).Flow(flow.Id).Limit(10).Execute()
	if err = omni.AsError(err, resp); err != nil {
		log.Fatal(err)
	}
	fmt.Printf("flows sample ok: %s is %s; %d execution(s) listed\n", run.Id, run.Status, len(page.Data))
}
