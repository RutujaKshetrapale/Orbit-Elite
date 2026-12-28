# Agentic AI Architecture — ORBIT

**AI Runtime Stack:** Python 3.12+ + **AWS Strands Agents SDK** on **Amazon Bedrock AgentCore Runtime**  
**Model Platform:** Amazon Bedrock (Amazon Nova / Anthropic Claude in `ap-south-1`)  
**Tool & Security Plane:** Model Context Protocol (MCP) + **AgentCore Gateway** + **AgentCore Identity** + **AgentCore Policy (Cedar)** + **AgentCore Observability**

---

## 1. Architectural Principles & Boundaries

1. **Strict Scope Separation**: Python + Strands is confined **exclusively** to the `Agent Service` for AI reasoning, extraction, semantic cross-checking, investigation, and explanation drafting.
2. **Authoritative Business Logic Stays in .NET**: All supplier records, document lifecycle state, deterministic policy rules (`Policy Service`), and human approvals (`Approval Service`) live in `.NET 10 LTS` microservices.
3. **Zero Direct Database / S3 Raw Access**: Agents never access DynamoDB tables directly and never execute shell, arbitrary filesystem, or external internet calls. Every tool invocation traverses **AgentCore Gateway** via **MCP**, authorized by **AgentCore Identity + AWS IAM** and **AgentCore Policy (Cedar)**.
4. **Workflow vs. Reasoning Boundary**: **AWS Step Functions** orchestrates the overall business workflow (stages, retries, timeouts, persistence calls). **Strands Agents** execute bounded reasoning and tool calls inside each workflow task—never duplicating Step Functions' business state machine.

---

## 2. AgentCore & Strands Architecture Diagram

```mermaid
flowchart TB
    SFN[AWS Step Functions\nBusiness Workflow Orchestrator] -->|Invoke Session| ACR[Amazon Bedrock AgentCore Runtime\nIsolated microVM per Session]

    subgraph Strands["Python Agent Service (AWS Strands Agents SDK)"]
        A5[5. Investigation Coordinator Agent]
        A1[1. Document Intelligence Agent]
        A2[2. Evidence Verification Agent]
        A3[3. Compliance Investigation Agent]
        A4[4. Policy Analysis Agent]
        A6[6. Recommendation Agent]
    end

    ACR --> Strands
    Strands <-->|Bedrock Converse / Model Calls| BR[Amazon Bedrock\nNova / Claude]
    Strands -->|MCP Tool Discovery & Calls| ACG[AgentCore Gateway]

    subgraph Gov["AgentCore Governance & Telemetry"]
        ACI[AgentCore Identity + AWS IAM]
        ACP[AgentCore Policy\nDeterministic Cedar Rules]
        ACO[AgentCore Observability\nOTel + CloudWatch]
    end

    ACG --- ACI
    ACG --- ACP
    ACR --- ACO
    ACG --- ACO

    ACG -->|Authorized MCP Targets| DOC[Document Service\nSanitized Artifacts Only]
    ACG -->|Authorized MCP Targets| EVD[Evidence Service\nRead Extracted Fields / Graph]
    ACG -->|Authorized MCP Targets| POL[Policy Service\nRead Policy Definitions & Eval]
    ACG -->|Authorized MCP Targets| INV[Investigation Service\nRead Checklist / Findings]
```

---

## 3. Specialized Agent Specifications (Implemented via AWS Strands)

All 6 agents use Strands structured outputs (`structured_output_model` via Pydantic) and hard execution bounds (`max_iterations`, timeout, and token budget).

| # | Agent | Responsibility | Permitted MCP Tools (via AgentCore Gateway) | Explicit Boundaries & Escalation |
|---|---|---|---|---|
| **1** | **Document Intelligence Agent** | Classify document, extract structured fields with `page_number` & `source_excerpt`, score `confidence`, flag `is_missing` | `doc__get_sanitized_artifact`, `doc__get_schema` | Scoped to **one document**; cannot view other cases/docs or policy rules; `< 0.60` classification confidence flags human review |
| **2** | **Evidence Verification Agent** | Compare normalized fields across active documents; propose `CORROBORATES`, `CONTRADICTS`, `EXPIRED_FOR` edges | `evd__get_case_fields`, `evd__normalize_id`, `evd__check_dates` | Read-only within `case_id`; never merges ambiguous names silently (emits `CONTRADICTS` -> human review) |
| **3** | **Compliance Investigation Agent** | Inspect evidence graph + metadata against checklist (`case_type`, `country`, `risk_tier`); produce structured `Finding` items | `evd__get_graph`, `inv__get_checklist`, `doc__get_metadata` | Cannot dismiss `HIGH`/`CRITICAL` contradictions from Agent 2; no external web tools |
| **4** | **Policy Analysis Agent** | Map evidence & findings to clauses in pinned `PolicyDefinition`; highlight ambiguities | `pol__get_policy_definition`, `inv__get_findings` | **Advisory only.** Cannot execute `Policy Service` evaluation or alter rule verdicts |
| **5** | **Investigation Coordinator Agent** | Analyze case state (initial vs. doc v2 re-run), recommend bounded execution plan & validate completeness | `inv__get_run_context`, `doc__get_metadata` | Cannot bypass `Policy Service`, cannot spawn unbounded loops, capped by Step Functions & Strands limits |
| **6** | **Recommendation Agent** | Draft executive summary, key risks, and citation packet based on **authoritative** `PolicyEvaluation` | `pol__get_evaluation`, `inv__get_findings`, `evd__get_graph` | **Hard Guard in `.NET` Recommendation Service**: rejects any `RECOMMEND_APPROVE` if `PolicyEvaluation.outcome != ELIGIBLE_FOR_APPROVAL` |

---

## 4. AgentCore Governance Controls

### 4.1 AgentCore Gateway & Model Context Protocol (MCP)
- Tools are registered as managed targets behind **AgentCore Gateway** (e.g., `DocumentToolsTarget`, `EvidenceToolsTarget`, `PolicyToolsTarget`, `InvestigationToolsTarget`).
- Strands discovers only authorized tool schemas at runtime via MCP `listTools`, decoupling tool endpoints from agent code.

### 4.2 AgentCore Policy (Cedar)
- **Deterministic Tool Authorization**: Before any MCP tool invocation executes, AgentCore Policy evaluates **Cedar** policies enforcing:
  - Agent role scoping (e.g., `DocumentIntelligence` principal may invoke `DocumentToolsTarget___get_sanitized_artifact` ONLY, never `PolicyToolsTarget`).
  - Resource scoping (`context.case_id == resource.case_id`).
  - Write prohibition (no agent principal has permission to call `ApprovalService` or mutate `PolicyService` evaluations).

### 4.3 AgentCore Identity & Runtime Isolation
- **microVM Isolation**: AgentCore Runtime runs each investigation session in an isolated microVM, eliminating cross-tenant/cross-case memory leakage.
- **Identity Propagation**: AgentCore Identity exchanges scoped credentials/SigV4 tokens downstream so `.NET` services audit the exact agent principal alongside user `correlation_id`.

### 4.4 AgentCore Observability
- Emits OpenTelemetry (`trace_id`, `span_id`) spans across Runtime, Gateway, Identity, and Cedar Policy decisions into CloudWatch (`/AWS/Bedrock-AgentCore`), tracking `Invocations`, `Latency`, `AllowDecisions`, `DenyDecisions`, and token consumption—linked back to `Investigation Service` via `agentcore_trace_id`.

---

## 5. Prompt Injection Defense & Execution Budgets

1. **Untrusted Data Isolation**: All OCR/extracted text is retrieved via `doc__get_sanitized_artifact` (never raw binary PDFs) and enclosed inside `<untrusted_document_content>` tags with explicit instruction-vs-data separation.
2. **Deterministic Guardrails**: Cedar policies at AgentCore Gateway prevent injected prompts from invoking unauthorized tools, while `.NET` `Policy Service` & `Recommendation Service` validate outputs deterministically.
3. **Token, Time & Iteration Caps**:
   - Per-agent Strands iteration cap: `max_turns = 5`.
   - Per-session Runtime timeout: `120s`.
   - Per-case token budget: `80,000` tokens (checked by `Investigation Service` before invoking Step Functions & tracked per `AgentExecutionTrace`).
4. **Local Development Parity**: Developers run Strands agents locally with `MockBedrockModel` / local MCP tool stubs before deploying containers to AgentCore Runtime in `ap-south-1`.
