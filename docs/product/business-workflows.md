# Business Workflows — ORBIT

This document defines the end-to-end business workflows for ORBIT's initial domain: **Enterprise Supplier Onboarding & Vendor Evidence Verification**.

---

## 1. Workflow Overview

ORBIT separates workflows into **three governance zones**:
1. **Ingestion & Intelligence Zone** (Automated, AWS Step Functions + `.NET` Services + Strands Agent Service): File validation, extraction, cross-document comparison, multi-agent investigation, deterministic policy evaluation.
2. **Human Governance Zone** (Authenticated React UI + Approval Service): Case inspection, discrepancy resolution, approval/rejection/evidence request.
3. **Event-Driven Notification & Integration Zone** (Amazon EventBridge + SQS Subscribers): Reviewer notifications, SLA escalations, vendor follow-up alerts, and post-approval ERP webhook delivery.

---

## 2. Primary Workflow: End-to-End Supplier Onboarding Verification

```mermaid
flowchart TD
    A[Analyst creates Supplier & Case] --> B[Upload Documents via Presigned S3 URLs]
    B --> C[File Validation: MIME, Size, Checksum]
    C -->|Invalid| C1[Mark Document VALIDATION_FAILED & Notify Analyst]
    C -->|Valid| D[Document Intelligence Agent: Classify & Extract Fields]
    D --> E[Evidence Verification Agent: Build Graph & Cross-Check]
    E --> F[Compliance Investigation Agent: Detect Gaps & Red Flags]
    F --> G[Policy Analysis Agent + Deterministic .NET Policy Service]
    G --> H{Policy Outcome}
    H -->|ADDITIONAL_EVIDENCE_REQUIRED| I[Recommendation Service: Missing Evidence Summary]
    H -->|BLOCKED_BY_POLICY| J[Recommendation Service: Policy Block Report]
    H -->|HUMAN_REVIEW_REQUIRED| K[Recommendation Service: Discrepancy & Risk Brief]
    H -->|ELIGIBLE_FOR_APPROVAL| L[Recommendation Service: Verification Summary]
    I --> M[EventBridge: Emit Missing Evidence Request]
    J --> N[Case -> BLOCKED / Escalate]
    K --> O[Case -> AWAITING_HUMAN_REVIEW]
    L --> O
    O --> P[EventBridge: Notify Assigned Compliance Reviewer]
    P --> Q{Human Reviewer Decision}
    Q -->|Request More Evidence| I
    Q -->|Reject| R[Case -> REJECTED + Audit + EventBridge Notify]
    Q -->|Approve| S[Case -> APPROVED + Audit + EventBridge ERP Sync]
```

### Step-by-Step Breakdown
1. **Case Initialization**: Procurement Analyst creates a `Supplier` (if new) and opens a `Case` (`INITIAL_ONBOARDING`, assigned policy e.g. `supplier-onboarding-default@1.0.0`). Case status starts in `DRAFT` and moves to `COLLECTING_EVIDENCE`.
2. **Document Upload**: Analyst uploads documents (e.g., Incorporation Certificate, Tax Certificate, Bank Letter, MSA). For each file, frontend requests a presigned upload URL (`POST /api/v1/cases/{case_id}/documents/upload-url`), uploads directly to S3, and confirms or triggers S3 EventBridge upload notification.
3. **Validation & Versioning**: Ingestion validator checks magic bytes, file size (<= 25 MB), SHA-256 hash (detecting exact duplicates), and creates `Document` v1 (or increments version if replacing an existing logical document).
4. **Investigation Trigger**: Once documents are uploaded (automatically per batch or explicitly via `POST /api/v1/cases/{case_id}/investigations`), Step Functions transitions Case to `PROCESSING_DOCUMENTS` -> `INVESTIGATING`.
5. **Document Intelligence**: Document Intelligence Agent extracts structured fields with page references, confidence scores, and missing-field alerts.
6. **Evidence Verification & Graph Construction**: Evidence Verification Agent compares extracted fields across all active documents in the Case, creating `CORROBORATES`, `CONTRADICTS`, and `EXPIRED_FOR` edges.
7. **Compliance Investigation**: Compliance Investigation Agent reviews the evidence graph against the case's mandatory evidence checklist and risk indicators, producing structured `Finding` items.
8. **Policy Analysis & Deterministic Evaluation**: Policy Analysis Agent prepares clause mappings via AgentCore; then the **deterministic `.NET` Policy Service** executes the pinned policy ruleset and produces the authoritative `PolicyEvaluation` (`ELIGIBLE_FOR_APPROVAL`, `HUMAN_REVIEW_REQUIRED`, `ADDITIONAL_EVIDENCE_REQUIRED`, or `BLOCKED_BY_POLICY`).
9. **Recommendation Generation**: Recommendation Agent drafts an explainable narrative; the `.NET` **Recommendation Service** validates it against the authoritative Policy Service outcome and persists the `Recommendation`.
10. **Human Review & Decision**:
    - Cases in `AWAITING_HUMAN_REVIEW` appear in the Approval Service Reviewer Queue.
    - Reviewer inspects source PDFs, extracted fields, React Flow evidence graph, discrepancy matrix, and policy checklist.
    - Reviewer submits `APPROVE`, `REJECT`, or `REQUEST_ADDITIONAL_EVIDENCE` with rationale.
11. **Post-Decision Event Routing (EventBridge)**:
    - On `APPROVED`: EventBridge routes `CaseApproved` to configured notification/ERP webhook targets.
    - On `REJECTED`: EventBridge routes `CaseRejected` to compliance notification targets.
    - On `ADDITIONAL_EVIDENCE_REQUIRED`: EventBridge routes `AdditionalEvidenceRequired` with itemized missing/expired checklist.

---

## 3. Secondary Workflows

### 3.1 Additional Evidence Resubmission & Re-Investigation
1. Case is in `ADDITIONAL_EVIDENCE_REQUIRED`.
2. Analyst uploads a new document or a new version (`version = 2`) of an expired/illegible document.
3. ORBIT creates a `SUPERSEDES` edge from v2 -> v1, marks v1 as inactive for current evaluation (while keeping v1 in storage and audit history), and triggers a new `InvestigationRun`.
4. Only stale/affected document extractions are re-run (cost optimization), while cross-document verification, compliance investigation, policy evaluation, and recommendation re-run over the updated active document set.

### 3.2 High-Risk Bank Account Change Verification (`BANK_CHANGE`)
1. Existing `APPROVED` supplier requests bank account update.
2. Analyst opens a `BANK_CHANGE` case requiring: new `BANK_VERIFICATION`, existing `COMPANY_REGISTRATION` (or linked baseline), and signed amendment / `SUPPLIER_AGREEMENT`.
3. Policy `bank-change-strict@1.0.0` mandates `HUMAN_REVIEW_REQUIRED` on *all* bank changes (even if 100% corroborated) so no AI/auto-rule can bypass financial fraud controls.

### 3.3 Certificate Expiry & Annual Renewal (`ANNUAL_RENEWAL`)
1. Scheduled EventBridge Scheduler rule triggers Document Service / renewal check daily against `GET /api/v1/documents/expiring?days=30`.
2. For suppliers with expiring insurance/tax/compliance certificates, ORBIT emits `DocumentExpiringSoon` events to notify procurement owners.

### 3.4 Failed Processing Recovery
1. If Bedrock throttles beyond Step Functions retries or a PDF is corrupted, Step Functions marks the `InvestigationRun` / `Document` as `FAILED`, writes an `AuditEvent` via Audit Service, and routes the failure to an operational alert (CloudWatch Alarm + SNS/EventBridge ops notification).
2. Operator or Analyst inspects error code, fixes/re-uploads corrupted file or clicks **Retry Investigation** (`POST /api/v1/cases/{case_id}/investigations`) using idempotency protection.
