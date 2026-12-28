# ADR-003: Workflow Orchestration (AWS Step Functions vs. Strands Agents)

**Status:** Accepted (Revised 2026-12-28)  
**Owners:** Principal Cloud Architect / AWS Solutions Architect  

---

## Context
ORBIT executes multi-stage business workflows (supplier onboarding, document validation, multi-agent investigation, deterministic policy evaluation, human approval waiting/resumption, and failure recovery). Earlier Stage 0 drafts also included **n8n** for external notifications and ERP webhooks.

## Decision
1. **AWS Step Functions** is the single authoritative **business workflow orchestrator** for:
   - Supplier onboarding & document processing pipelines.
   - Investigation lifecycle & invoking AgentCore Runtime sessions.
   - Invoking the deterministic `.NET` Policy Service and Recommendation Service.
   - Human approval wait/callback states, retries, timeouts, and failure recovery.
2. **Strands Agents** handle **bounded reasoning, tool selection via MCP, and investigation** inside individual workflow steps—never duplicating Step Functions' overall business state machine.
3. **n8n Removed / Superseded**: External n8n automation is removed from the finalized stack to avoid unnecessary container/webhook infrastructure; external notifications and downstream events are routed natively via **Amazon EventBridge + Amazon SQS**.

## Alternatives Considered
1. **Duplicating Business Workflow Orchestration Inside Strands / Python**:
   - *Rejected*: Embedding long-running onboarding state, retries, and approval waits inside an AI agent loop couples business reliability to LLM execution and violates deterministic governance.
2. **Retaining n8n Alongside Step Functions**:
   - *Superseded*: Introduces extra container hosting, secret rotation, and attack surface without an immediate MVP requirement. Can be re-evaluated post-MVP via EventBridge API Destinations if low-code SaaS connectors are needed.

## Consequences
- **Positive**: Clear separation between workflow state (Step Functions), deterministic business enforcement (`.NET`), and bounded AI reasoning (Strands/AgentCore). Fewer moving parts to secure and maintain.
- **Negative**: Future third-party SaaS integrations (e.g., Jira/Slack) will require lightweight EventBridge targets or a future approved integration ADR.
