# n8n Integration Architecture — ORBIT *(SUPERSEDED)*

> **Status: SUPERSEDED (2026-12-28)**  
> During Architecture Finalization, **n8n** was removed from ORBIT's active MVP technology stack in favor of native **AWS Step Functions** (workflow orchestration) and **Amazon EventBridge + Amazon SQS** (event routing and notifications).  
> See [technology-stack.md](./technology-stack.md) and [ADR-003](../decisions/ADR-003-workflow-orchestration.md).

---

## Why n8n Was Superseded in the Finalized Architecture

1. **Stack Simplicity & Security Perimeter**: Running an external n8n container introduces additional secret management, webhook attack surface, and container patching overhead without a strong justification when AWS EventBridge + Step Functions already handle event routing, retries, DLQs, and scheduled triggers natively in `ap-south-1`.
2. **Strict No-Unjustified-Infrastructure Rule**: Per ORBIT's finalized architecture principles, third-party automation engines are excluded unless a documented requirement justifies them.
3. **Future Re-Introduction Path**: If a future enterprise customer specifically requires low-code SaaS connectors (e.g., Jira/ServiceNow/SAP visual flows), an EventBridge API Destination subscriber may be re-evaluated via a formal ADR using the signed-webhook and `INTEGRATION_SERVICE` RBAC pattern originally documented here.
