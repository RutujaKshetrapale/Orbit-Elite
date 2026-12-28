# Product Requirements Document (PRD) — ORBIT

**Document Status:** Draft v1.0 (Stage 0)  
**Product:** ORBIT — Enterprise Evidence Intelligence & Agentic Decision Platform  
**Initial Domain:** Enterprise Supplier Onboarding & Vendor Evidence Verification  

---

## 1. Product Vision & Strategic Purpose

ORBIT turns fragmented enterprise supplier documents into structured, cross-verified, policy-evaluated, and human-governed decisions.

Unlike traditional document management systems (DMS) that merely store files, or naive LLM wrappers that summarize single PDFs without deterministic controls, ORBIT treats every uploaded document as **evidence** inside a broader verification case. ORBIT extracts structured claims with exact page/field provenance, connects claims across documents into an **Evidence Relationship Graph**, investigates contradictions and gaps through specialized constrained AI agents (Python + AWS Strands on Amazon Bedrock AgentCore), evaluates mandatory compliance gates via a **deterministic versioned .NET Policy Service**, and routes decisions to authorized human reviewers with a complete, append-only audit trail.

### Long-Term Extensibility
While Stage 1–10 target **Supplier Onboarding & Vendor Evidence Verification**, the core primitives (`Case`, `Document`, `ExtractedField`, `EvidenceRelationship`, `Finding`, `Policy`, `PolicyEvaluation`, `Recommendation`, `Approval`, `AuditEvent`) are domain-agnostic. Future modules (Customer KYB, Insurance Claims Evidence Review, Regulatory Audit Readiness, M&A Due Diligence) can plug in new document schemas, checklists, and policy packs without rewriting ingestion, graph intelligence, or governance.

---

## 2. Business Problem

Large enterprises onboard hundreds to thousands of suppliers annually across jurisdictions. Procurement, legal, tax, and compliance teams collect packages containing:
- Company registration / incorporation certificates
- Tax registration certificates (e.g., VAT, EIN, GST, W-8/W-9)
- Bank verification letters / voided checks / IBAN confirmations
- Operating & business licenses
- Compliance & insurance certificates (ISO 27001, SOC 2, ESG, liability insurance)
- Master supplier agreements (MSAs)
- Purchase orders (POs) and commercial invoices

### Pain Points in Current Manual & DMS Workflows
1. **Fragmented Evidence**: Documents arrive over weeks via email or portals with no semantic linkage between what a bank letter claims and what the incorporation certificate states.
2. **Silent Contradictions**: Legal entity names ("Acme Holdings Ltd." vs. "Acme Trading LLC"), registration numbers, signatories, or jurisdiction addresses conflict across documents and slip past cursory visual checks.
3. **Temporal Blindness**: Certificates expire mid-onboarding or have effective dates inconsistent with contract start dates.
4. **Opaque Decisions & Audit Failures**: When a supplier is approved or rejected, organizations lack immutable traceability showing *which version of which document* satisfied *which version of which policy rule* and who signed off.
5. **Unbounded AI Risk**: Deploying generic document chatbots introduces hallucinations, prompt injection vulnerability from malicious vendor PDFs, and non-deterministic approval logic unacceptable to internal audit and regulators.

---

## 3. Target Users & Summary Personas

Detailed personas are documented in [user-personas.md](./user-personas.md). Summary:
- **Procurement Onboarding Analyst (Submitter / Case Coordinator)**: Creates supplier verification cases, uploads/requests vendor documents, resolves basic missing-document gaps.
- **Compliance & Risk Reviewer (Investigator / Approver)**: Reviews evidence graphs, investigates cross-document contradictions and agent findings, executes `APPROVE`, `REJECT`, or `REQUEST_ADDITIONAL_EVIDENCE`.
- **Policy & Governance Administrator**: Authors, tests, versions, and activates deterministic compliance policy rulesets and mandatory document matrices.
- **Internal / External Auditor**: Read-only access to complete case dossiers, evidence citations, policy evaluations, agent cost/execution logs, and append-only audit trails.
- **External Integration Consumer (EventBridge Webhook / Future Connector)**: Controlled downstream notification and ERP sync subscriber consuming domain events without direct access to core databases or approvals.

---

## 4. Functional Requirements

### FR-1: Supplier & Case Management
- **FR-1.1**: System shall allow authorized users to create, search, and view Supplier records (`legal_name`, `country_code`, `tax_id`, `registration_number`, `risk_tier`, `onboarding_status`).
- **FR-1.2**: System shall allow creation of Verification Cases linked to a Supplier (`case_type`: `INITIAL_ONBOARDING`, `ANNUAL_RENEWAL`, `BANK_CHANGE`, `COMPLIANCE_RECHECK`; `priority`; `target_policy_id`).
- **FR-1.3**: System shall enforce explicit Case lifecycle state transitions (`DRAFT` -> `COLLECTING_EVIDENCE` -> `PROCESSING_DOCUMENTS` -> `INVESTIGATING` -> `POLICY_EVALUATION` -> `AWAITING_HUMAN_REVIEW` / `ADDITIONAL_EVIDENCE_REQUIRED` -> `APPROVED` / `REJECTED` / `BLOCKED`).

### FR-2: Enterprise Document Ingestion
- **FR-2.1**: System shall issue time-limited, size- and MIME-constrained presigned upload URLs (S3 in AWS; local signed endpoint in dev) so binaries never traverse API Gateway/Lambda payloads.
- **FR-2.2**: System shall validate uploaded files before intelligence processing: allowed MIME/magic-bytes (`application/pdf`, `image/png`, `image/jpeg`), max file size (default 25 MB), SHA-256 checksum deduplication, and malware/structural sanity checks.
- **FR-2.3**: System shall support document versioning (`version = 1, 2, ...`) when a supplier submits a replacement document, preserving prior versions for auditability and marking `SUPERSEDES` edges.
- **FR-2.4**: System shall support document metadata classification (`document_type`, `issued_date`, `expiry_date`, `issuing_authority`, `language`).

### FR-3: Document Intelligence & Extraction
- **FR-3.1**: System shall extract structured fields specific to the classified document type (e.g., `legal_entity_name`, `registration_number`, `tax_id`, `bank_account_holder`, `iban_or_account_last4`, `swift_bic`, `effective_date`, `expiry_date`, `signatory_name`).
- **FR-3.2**: Every extracted field MUST retain provenance: `document_id`, `document_version`, `page_number`, and `source_excerpt` (or bounding reference).
- **FR-3.3**: Every extracted field MUST record a numeric `confidence` score (`0.0`–`1.0`) and an `uncertainty_reason` when confidence falls below the configured threshold (default `< 0.80`) or text is illegible.
- **FR-3.4**: System shall identify and flag mandatory fields expected for a document type that are absent or unreadable.

### FR-4: Evidence Relationship Intelligence
- **FR-4.1**: System shall compare normalized extracted fields across all active documents in a Case (e.g., entity name fuzzy/canonical match, tax ID exact match, address match, date consistency).
- **FR-4.2**: System shall persist typed directed relationships in the Case Evidence Graph: `CORROBORATES`, `CONTRADICTS`, `SUPPORTS_REQUIREMENT`, `SUPERSEDES`, `EXPIRED_FOR`, `MISSING_LINK`.
- **FR-4.3**: Every contradiction or expiry finding shall link directly to the conflicting source document versions, page numbers, and field values.
- **FR-4.4**: Frontend shall provide an inspectable Evidence Graph view and side-by-side discrepancy comparison matrix.

### FR-5: Hybrid Multi-Agent Investigation
- **FR-5.1**: System shall implement six distinct, bounded agents using the AWS Strands Agents SDK on Amazon Bedrock AgentCore Runtime: Document Intelligence, Evidence Verification, Compliance Investigation, Policy Analysis, Investigation Coordinator, and Recommendation.
- **FR-5.2**: Investigation execution shall be orchestrated via AWS Step Functions and bounded Strands reasoning loops; agents access tools exclusively through Model Context Protocol (MCP) via AgentCore Gateway governed by AgentCore Policy (Cedar) and cannot bypass `.NET` services.
- **FR-5.3**: All agent outputs shall conform strictly to versioned schemas validated by both the Agent Service and the receiving `.NET` business services; invalid outputs trigger bounded retry/repair or escalation, never silent corruption.
- **FR-5.4**: System shall record per-agent token usage, latency, model identifier, prompt version, and estimated USD cost per investigation run via AgentCore Observability and Investigation Service telemetry.

### FR-6: Deterministic Policy Service
- **FR-6.1**: System shall evaluate every investigated Case through the deterministic, side-effect-free `.NET` **Policy Service** using a pinned `policy_id` and `policy_version`.
- **FR-6.2**: Policy Engine outputs MUST be one of four controlled outcomes:
  - `ELIGIBLE_FOR_APPROVAL`
  - `HUMAN_REVIEW_REQUIRED`
  - `ADDITIONAL_EVIDENCE_REQUIRED`
  - `BLOCKED_BY_POLICY`
- **FR-6.3**: Policy evaluations shall produce rule-by-rule pass/fail/not-applicable explanations citing the evidence IDs and findings evaluated.
- **FR-6.4**: AI agents cannot override or alter a Policy Engine outcome.

### FR-7: Human Approval Governance
- **FR-7.1**: High-impact case outcomes (`APPROVED`, `REJECTED`, or overriding `HUMAN_REVIEW_REQUIRED`) require an authenticated human decision via Cognito-verified identity.
- **FR-7.2**: Reviewers shall be able to inspect original documents (presigned view URL), extracted fields with page citations, evidence graph contradictions, agent findings, policy rule results, and AI recommendation before acting.
- **FR-7.3**: Reviewers can execute `APPROVE`, `REJECT`, or `REQUEST_ADDITIONAL_EVIDENCE` with a mandatory structured rationale (`min_length = 20` characters) and explicit acknowledgement of open high-severity findings if approving with warnings.
- **FR-7.4**: A user with `BLOCKED_BY_POLICY` cannot be `APPROVED` via standard approval; it requires policy remediation (new evidence) or an explicit documented executive exception workflow (out of MVP scope, blocked by rule in MVP).

### FR-8: Enterprise Auditability
- **FR-8.1**: All state-changing events (uploads, validations, extractions, agent runs, findings, policy evaluations, recommendations, approvals, failures/recoveries, n8n notifications) shall generate an append-only `AuditEvent`.
- **FR-8.2**: Audit events shall include `correlation_id`, `actor_type`, `actor_id`, `timestamp_utc`, `previous_state`, `new_state`, and cryptographic `payload_hash`.
- **FR-8.3**: Application APIs and IAM roles shall strictly prohibit editing or deleting audit events.

### FR-9: Event-Driven Notifications & Downstream Integrations
- **FR-9.1**: ORBIT shall emit schema-versioned domain events via Amazon EventBridge (`CaseAwaitingHumanReview`, `AdditionalEvidenceRequired`, `CaseApproved`, `CaseRejected`) to power reviewer notifications, SLA reminders, and downstream ERP synchronization.
- **FR-9.2**: Any downstream integration or webhook callback into ORBIT shall authenticate via Cognito M2M credentials (`INTEGRATION_SERVICE` scope) and supply an `Idempotency-Key`. *(Note: External n8n workflow tooling was removed from the finalized MVP stack in favor of native AWS Step Functions + EventBridge; see [ADR-003](../decisions/ADR-003-workflow-orchestration.md).)*

---

## 5. Non-Functional Requirements

| Category | Requirement | Target / Mechanism |
|---|---|---|
| **Security** | Encryption in transit & at rest | TLS 1.2+ everywhere; KMS SSE-KMS for S3, DynamoDB, SQS, Secrets Manager |
| **Security** | Least-privilege IAM | Per-function IAM policies; explicit `Deny` on `UpdateItem`/`DeleteItem` for audit store |
| **Security** | Prompt injection defense | Untrusted PDF text isolated in XML/JSON data delimiters; zero dynamic code/tool execution from doc text; strict output schemas |
| **Reliability** | Idempotent event handling | Deterministic idempotency keys (`IDEMP#...`) with conditional DynamoDB writes |
| **Reliability** | Failure recovery | SQS DLQs (`maxReceiveCount=3`), Step Functions exponential backoff, manual case re-drive API |
| **Performance** | Interactive API latency | p95 < 400 ms for read/CRUD APIs (excluding LLM async workflows) |
| **Performance** | Async investigation SLA | End-to-end 5-document case investigation < 120 seconds (async Step Functions) |
| **Scalability** | Serverless elasticity | Concurrent case isolation via Step Functions + SQS; Lambda reserved concurrency caps to prevent Bedrock throttling |
| **Observability** | Distributed tracing | `X-Correlation-ID` propagated from API Gateway -> SQS/EventBridge -> Step Functions -> Agents -> DynamoDB -> n8n |
| **Cost Control** | Local-first dev & token caps | Mock adapters for AWS/Bedrock in Stages 1–6; per-case max token & agent-iteration hard caps |
| **Maintainability** | Service isolation & testability | Independent `.NET 10 LTS` microservices + xUnit; >= 85% unit test coverage on Policy Service & Approval guards |

---

## 6. Core Business Rules

1. **BR-01 (No Autonomous Approval)**: No AI agent or external event consumer may transition a Case to `APPROVED` or `REJECTED`. Only an authenticated human with `APPROVER` / `COMPLIANCE_REVIEWER` role may finalize a Case via the Approval Service.
2. **BR-02 (Policy Precedence)**: If the deterministic Policy Engine evaluates to `BLOCKED_BY_POLICY`, the Recommendation Agent must reflect the block and the API must reject any `APPROVE` request in MVP.
3. **BR-03 (Minimum Mandatory Evidence)**: For `INITIAL_ONBOARDING` (Standard Risk), a case requires at least: `COMPANY_REGISTRATION`, `TAX_CERTIFICATE`, `BANK_VERIFICATION`, and `SUPPLIER_AGREEMENT` (configurable per policy version & country/risk tier).
4. **BR-04 (Expiry Rule)**: Any compliance certificate, business license, or tax certificate with `expiry_date < evaluation_date_utc` automatically triggers an `EXPIRED_FOR` edge and fails the currency policy rule.
5. **BR-05 (Identity Consistency)**: If `legal_entity_name` or `tax_id` contradicts across two active documents above a deterministic mismatch threshold (e.g., normalized Levenshtein similarity < 0.85 for names, or non-matching alphanumeric `tax_id`), a `CONTRADICTS` edge of severity `HIGH` is created, forcing at least `HUMAN_REVIEW_REQUIRED`.
6. **BR-06 (Low-Confidence Escalation)**: Any mandatory field extracted with `confidence < 0.75` cannot auto-pass a policy check and forces `HUMAN_REVIEW_REQUIRED` (or `ADDITIONAL_EVIDENCE_REQUIRED` if unreadable).
7. **BR-07 (Append-Only Audit Invariant)**: Every state transition on `Case`, `Document`, `PolicyEvaluation`, and `Approval` must atomically or reliably emit an `AuditEvent`.
8. **BR-08 (Segregation of Duties)**: The user who created/submitted the Case or uploaded evidence (`created_by`) cannot be the final `APPROVER` for the same Case in production mode (configurable flag for single-user local dev testing, enforced in prod).

---

## 7. User Stories & Acceptance Criteria (MVP Slice)

- **US-01 (Upload & Validate Evidence)**: As a Procurement Analyst, I want to upload a supplier's PDF documents directly via secure URLs so that files are versioned and validated without size/timeout errors.
  - *AC*: Presigned URL returned in < 500 ms; invalid MIME or > 25 MB rejected; valid upload triggers async extraction and updates status to `EXTRACTED` or `VALIDATION_FAILED`.
- **US-02 (Inspect Provenance)**: As a Compliance Reviewer, I want to click any extracted field (e.g., Tax ID) and see the source document version, page number, and extraction confidence so I can trust or challenge AI extraction.
  - *AC*: UI displays field value, confidence badge, page number, and excerpt; low-confidence fields (< 0.80) are visually highlighted.
- **US-03 (Cross-Document Contradiction Detection)**: As a Compliance Reviewer, I want ORBIT to automatically highlight when the company name on the Bank Verification Letter differs from the Company Registration Certificate so I do not approve fraudulent or mismatched entities.
  - *AC*: Evidence graph renders a `CONTRADICTS` edge with both values, document citations, and `HIGH` severity finding.
- **US-04 (Explainable Policy Evaluation)**: As a Compliance Reviewer, I want to see the deterministic policy rules evaluated against the case with pass/fail reasons so I know why a case is `HUMAN_REVIEW_REQUIRED` vs `ELIGIBLE_FOR_APPROVAL`.
  - *AC*: Every rule in `PolicyEvaluation` displays `rule_id`, `policy_version`, `status`, and `evidence_refs`.
- **US-05 (Governed Human Decision)**: As an Approver, I want to approve, reject, or request additional evidence with a mandatory rationale so the decision is defensible during audits.
  - *AC*: Action requires Cognito JWT + `APPROVER` role; rationale < 20 chars rejected (422); segregation-of-duties enforced; `AuditEvent` recorded with actor ID and timestamp.
- **US-06 (Automated Reviewer Notification)**: As a Compliance Reviewer, I want an automated alert triggered via EventBridge when a high-priority case enters `AWAITING_HUMAN_REVIEW` so SLAs are met.
  - *AC*: Domain event emitted upon transition to `AWAITING_HUMAN_REVIEW`; notification target receives minimized summary and logs delivery status back via API.

---

## 8. Scope, Exclusions & MVP Definition

### MVP Definition (Stages 1–7 Core)
- Single tenant / single organization deployment (with `tenant_id` field reserved in schemas for future multi-tenancy).
- Domain: Supplier Onboarding (`INITIAL_ONBOARDING`, `BANK_CHANGE`, `ANNUAL_RENEWAL`).
- Document formats: PDF (text + scanned image pages), PNG, JPEG.
- All 6 specialized Strands agents running on Bedrock AgentCore Runtime (or local Strands + MockBedrockAdapter locally).
- Deterministic `.NET 10 LTS` Policy Service with 1–2 versioned supplier onboarding policy packs.
- React + TypeScript + Vite + Tailwind + shadcn/ui + React Flow + Recharts Reviewer Dashboard.
- EventBridge + Step Functions domain notifications & SLA tracking.

### Explicit Exclusions (Out of Scope for MVP)
- Real-time external government registry API lookups (e.g., live SEC, VIES, Companies House) — planned as future tool plugins after MVP.
- Automated payment/ERP disbursement execution directly from ORBIT (n8n only syncs approved master vendor status).
- Multi-tenant SaaS billing, custom SSO federation beyond Cognito User Pools, and mobile native apps.
- Autonomous approval without human sign-off (permanently excluded by design principle).
- Modifying or deleting historical audit logs.

---

## 9. Future Enhancements (Post-Stage 10)
1. **External Registry & Sanctions Enrichment**: Controlled read-only MCP/API tools for sanctions screening (OFAC/EU), VIES VAT validation, and corporate registry lookup.
2. **Multi-Jurisdiction Policy Inheritance**: Country-specific policy overlays (e.g., EU CSRD/GDPR vs. US W-9/SOC 2).
3. **Executive Policy Exception Workflow**: Dual-approver break-glass override for `BLOCKED_BY_POLICY` cases with time-bound expiry.
4. **Domain Packs**: Insurance Claims Evidence Verification, M&A Data Room Due Diligence, Internal Audit Evidence Testing.
5. **Continuous Monitoring**: Scheduled EventBridge triggers scanning upcoming certificate expirations 60/30/7 days prior to lapse.
