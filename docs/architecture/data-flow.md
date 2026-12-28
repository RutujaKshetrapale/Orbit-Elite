# Data Flow & Service Communication Architecture — ORBIT

This document details ORBIT's runtime data flows across **REST (external)**, **gRPC (internal synchronous)**, **EventBridge/SQS (asynchronous)**, **AWS Step Functions (workflow orchestration)**, and **MCP via AgentCore Gateway (agent tools)**.

---

## 1. Authentication & External Request Flow

```mermaid
sequenceDiagram
    autonumber
    participant U as React + Vite SPA
    participant C as Amazon Cognito
    participant G as API Gateway (JWT Authorizer)
    participant ALB as Private ALB
    participant S as Target .NET 10 Service (ECS)

    U->>C: Sign In (OIDC Auth Code + PKCE)
    C-->>U: Access + ID JWT (cognito:groups = [APPROVER, COMPLIANCE_REVIEWER])
    U->>G: HTTPS REST /api/v1/... (Bearer JWT, X-Correlation-ID)
    G->>G: Validate JWT signature, issuer, audience, expiry & throttle
    G->>ALB: Forward over VPC Link
    ALB->>S: Route to owning microservice
    S->>S: Verify JWT claims + RBAC policy + FluentValidation
    S-->>U: 200/201 JSON + X-Correlation-ID
```

---

## 2. Document Upload, Validation & Versioning Flow (Async Event-Driven)

```mermaid
sequenceDiagram
    autonumber
    participant SPA as React SPA
    participant DOC as Document Service (.NET 10)
    participant S3 as Amazon S3 (SSE-KMS)
    participant EB as Amazon EventBridge
    participant SQS as SQS Doc Validation Queue
    participant AUD as Audit Service (SQS / gRPC)

    SPA->>DOC: POST /api/v1/cases/{id}/documents/upload-url
    DOC->>DOC: Allocate document_id & version (VER#000N) in documents table
    DOC->>S3: Generate Presigned PUT URL (SSE-KMS, MIME, <= 25MB, 10m TTL)
    DOC->>EB: Emit DocumentUploadRequested (v1.0)
    DOC-->>SPA: 201 Created {document_id, version, upload_url}

    SPA->>S3: Direct PUT binary PDF/PNG/JPEG
    S3->>EB: ObjectCreated:Put
    EB->>SQS: Route to orbit-doc-validation-q
    SQS->>DOC: BackgroundService consumes message
    DOC->>DOC: Check Idempotency (S3 ETag) + Magic Bytes + PDF structure
    alt Invalid / Corrupt / Encrypted PDF
        DOC->>DOC: Mark VALIDATION_FAILED
        DOC->>EB: Emit DocumentValidationFailed (v1.0)
    else Valid Document
        DOC->>S3: Write sanitized page text/images to artifacts/ prefix
        DOC->>DOC: Mark UPLOADED (sha256, page_count)
        DOC->>EB: Emit DocumentValidated (v1.0)
    end
    EB->>AUD: Route events to Audit SQS -> append AuditEvent
```

---

## 3. Investigation, Step Functions & AgentCore Execution Flow

```mermaid
sequenceDiagram
    autonumber
    participant INV as Investigation Service (.NET 10)
    participant SFN as AWS Step Functions
    participant SUP as Supplier Service (gRPC)
    participant ACR as AgentCore Runtime (Python Strands)
    participant ACG as AgentCore Gateway (MCP + Cedar)
    participant DOC as Document Service
    participant EVD as Evidence Service
    participant POL as Policy Service (.NET 10)
    participant REC as Recommendation Service (.NET 10)

    INV->>SUP: gRPC TransitionCaseStatus(PROCESSING_DOCUMENTS)
    INV->>SFN: StartExecution(case_id, run_id, correlation_id)

    SFN->>ACR: Step 1: Invoke Document Intelligence Agent
    ACR->>ACG: MCP read_sanitized_artifact(doc_id, ver)
    ACG->>DOC: Fetch artifact metadata / S3 artifact
    ACR-->>SFN: Structured ExtractedFields JSON
    SFN->>EVD: Step 2: Persist & Normalize ExtractedFields (.NET gRPC/API)

    SFN->>ACR: Step 3: Invoke Coordinator + Evidence Verification + Compliance Agents
    ACR->>ACG: MCP get_case_extracted_fields / get_compliance_checklist
    ACG->>EVD: Read normalized fields
    ACR-->>SFN: Candidate EvidenceEdges + Findings JSON
    SFN->>EVD: Step 4: Persist EvidenceEdges & Discrepancies
    SFN->>INV: Step 5: Persist Findings & AgentExecution Telemetry

    SFN->>ACR: Step 6: Invoke Policy Analysis Agent (advisory mapping)
    SFN->>POL: Step 7: Execute Deterministic Policy Engine (.NET)
    POL-->>SFN: Authoritative PolicyEvaluation (outcome + rule_results)

    SFN->>ACR: Step 8: Invoke Recommendation Agent (constrained by PolicyEvaluation)
    ACR-->>SFN: Draft Recommendation JSON
    SFN->>REC: Step 9: Validate against PolicyOutcome Guard & Persist Recommendation
    SFN->>SUP: Step 10: TransitionCaseStatus(AWAITING_HUMAN_REVIEW / ADDITIONAL_EVIDENCE / BLOCKED)
```

---

## 4. Human Approval Governance Flow (Synchronous gRPC Guardrails)

```mermaid
sequenceDiagram
    autonumber
    participant REV as Reviewer (SPA)
    participant INV as Investigation Service (Dossier BFF)
    participant APR as Approval Service (.NET 10)
    participant POL as Policy Service (gRPC)
    participant SUP as Supplier Service (gRPC)
    participant AUD as Audit Service (gRPC + SQS)
    participant EB as EventBridge

    REV->>INV: GET /api/v1/cases/{id}/dossier
    INV->>INV: Parallel gRPC fan-out (1.5s deadline) across owning services
    INV-->>REV: 200 OK (Complete Explainable Case Dossier)

    REV->>APR: POST /api/v1/cases/{id}/approvals {decision: APPROVE, rationale, policy_eval_id}
    APR->>APR: Validate Cognito APPROVER role + FluentValidation (rationale >= 20 chars)
    APR->>SUP: gRPC GetCase(case_id) -> verify SoD (actor != created_by)
    APR->>POL: gRPC GetLatestEvaluation(case_id) -> block 409 if BLOCKED_BY_POLICY
    APR->>APR: Conditional DynamoDB Put ApprovalDecision
    APR->>AUD: gRPC RecordCriticalAuditEvent(CASE_APPROVED) (sync durability)
    APR->>SUP: gRPC TransitionCaseStatus(APPROVED)
    APR->>EB: Emit CaseApproved (v1.0)
    APR-->>REV: 201 Created {approval_id}
```

---

## 5. Failure, Timeout & Recovery Flow

1. **gRPC Transient Failure**: Polly v8 retries idempotent reads up to 2 times with jittered backoff; circuit breaker opens on sustained failures (`5` consecutive errors -> `30s` open) returning `503` or degraded non-critical dossier sections.
2. **SQS Poison Message**: After `maxReceiveCount = 3`, SQS routes failed messages to service DLQs (`orbit-{env}-doc-validation-dlq`, `orbit-{env}-audit-events-dlq`), firing CloudWatch Alarms.
3. **Step Functions Agent/Task Failure**: Step Functions catches timeouts/Bedrock throttling, retries with exponential backoff (`2s`, `BackoffRate: 2.0`, `MaxAttempts: 3`), and on terminal failure calls `Investigation Service` (`FailRun`) + `Supplier Service` (`FAILED`) + `Audit Service` (`INVESTIGATION_FAILED`). Operators can safely re-drive via `POST /api/v1/cases/{id}/investigations` with a new `Idempotency-Key`.
