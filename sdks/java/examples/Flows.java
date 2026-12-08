import mx.vinoc.omni.VinocClient;
import mx.vinoc.omni.generated.model.ExecutionPage;
import mx.vinoc.omni.generated.model.ExecutionStartBody;
import mx.vinoc.omni.generated.model.ExecutionStartResult;
import mx.vinoc.omni.generated.model.Flow;
import mx.vinoc.omni.generated.model.FlowCreateBody;
import mx.vinoc.omni.generated.model.FlowDefinitionBody;
import mx.vinoc.omni.generated.model.FlowPublishBody;
import mx.vinoc.omni.generated.model.FlowPublishResult;
import mx.vinoc.omni.generated.model.FlowValidation;

/** Omni Cauce flows: create, validate, publish, execute and list executions. */
public class Flows {
  public static void main(String[] args) throws Exception {
    String definitionYaml =
        "schema: cauce/v1\n"
            + "name: bienvenida-sdk\n"
            + "description: Created by an SDK sample\n"
            + "triggers:\n"
            + "  - {type: api}\n"
            + "start: fin\n"
            + "steps:\n"
            + "  - {id: fin, type: flow.end}\n";

    try (VinocClient client = VinocClient.builder().build()) { // credentials and company from the environment
      String ac = client.companyId();

      // 1. Create the draft. Creating never publishes. null: the SDK adds an Idempotency-Key.
      Flow flow = client.flows().flowCreate(ac, new FlowCreateBody().definitionYaml(definitionYaml), null);

      // 2. Validate (saves nothing). Every issue has a JSON pointer, a stable code and a message.
      FlowValidation check = client.flows().flowsValidate(ac, new FlowDefinitionBody().definitionYaml(definitionYaml));
      if (!check.getValid()) {
        throw new IllegalStateException("invalid definition: " + check.getIssues());
      }

      // 3. Publish the draft to production as a new revision.
      FlowPublishResult published = client.flows().flowPublish(ac, flow.getId(), null, null, new FlowPublishBody().note("SDK sample"));
      System.out.println("published revision " + published.getRevision().getNumber() + " to " + published.getEnvironment());

      // 4. Start an execution. The Idempotency-Key makes a retry return the same execution.
      ExecutionStartResult run =
          client.flows().flowExecutionStart(ac, flow.getId(), new ExecutionStartBody().contact("+5215512345678"), "sample-exec-1");

      // 5. List the executions of the flow, newest first.
      ExecutionPage page = client.flows().executionsList(ac, flow.getId(), null, null, null, null, null, 10);
      System.out.println("flows sample ok: " + run.getId() + " is " + run.getStatus() + "; " + page.getData().size() + " execution(s) listed");
    }
  }
}
