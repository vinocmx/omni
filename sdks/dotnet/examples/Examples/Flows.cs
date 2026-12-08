using System;
using System.Threading.Tasks;
using Vinoc.Omni.Generated.Model;

namespace Vinoc.Omni.Examples;

/// <summary>Omni Cauce flows: create, validate, publish, execute and list executions.</summary>
internal static class Flows
{
    private const string DefinitionYaml = """
        schema: cauce/v1
        name: bienvenida-sdk
        description: Created by an SDK sample
        triggers:
          - {type: api}
        start: fin
        steps:
          - {id: fin, type: flow.end}
        """;

    public static async Task RunAsync()
    {
        using var client = new VinocClient(); // credentials and company from the environment
        var ac = client.CompanyId ?? throw new InvalidOperationException("set VINOC_COMPANY_ID");

        // 1. Create the draft. Creating never publishes.
        var flow = await client.Flows.FlowCreateAsync(ac, new FlowCreateBody(definitionYaml: DefinitionYaml));

        // 2. Validate (saves nothing). Every issue has a JSON pointer, a stable code and a message.
        var check = await client.Flows.FlowsValidateAsync(ac, new FlowDefinitionBody(definitionYaml: DefinitionYaml));
        if (!check.Valid)
        {
            throw new InvalidOperationException("invalid definition: " + check.ToJson());
        }

        // 3. Publish the draft to production as a new revision.
        var published = await client.Flows.FlowPublishAsync(ac, flow.Id, flowPublishBody: new FlowPublishBody(note: "SDK sample"));
        Console.WriteLine($"published revision {published.Revision.Number} to {published.VarEnvironment}");

        // 4. Start an execution. The Idempotency-Key makes a retry return the same execution.
        var run = await client.Flows.FlowExecutionStartAsync(ac, flow.Id, new ExecutionStartBody(contact: "+5215512345678"), "sample-exec-1");

        // 5. List the executions of the flow, newest first.
        var page = await client.Flows.ExecutionsListAsync(ac, flow: flow.Id, limit: 10);
        Console.WriteLine($"flows sample ok: {run.Id} is {run.Status}; {page.Data.Count} execution(s) listed");
    }
}
