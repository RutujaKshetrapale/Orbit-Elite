# Database Design — ORBIT (Independent DynamoDB Ownership)

**Database Engine:** Amazon DynamoDB (On-Demand `PAY_PER_REQUEST`, SSE-KMS, PITR enabled in Staging/Prod)  
**Architectural Rule:** **Strict per-service data ownership.** No microservice may read or write another microservice's DynamoDB table directly. Cross-service data access occurs exclusively via gRPC, REST, or EventBridge/SQS events. See [ADR-004](../decisions/ADR-004-database-design.md).

---

## 1. Service-to-Table Ownership Matrix

| Owning Microservice | DynamoDB Table Name | Owned Entities | Notes |
|---|---|---|---|
| **Supplier Service** | `orbit-{env}-suppliers` | `Supplier`, `OnboardingCase`, `IdempotencyKey` | Owns supplier profile & authoritative `Case.status` |
| **Document Service** | `orbit-{env}-documents` | `DocumentVersion`, `ArtifactRef`, `IdempotencyKey` | Pairs with S3 bucket for raw binaries & sanitized artifacts |
| **Evidence Service** | `orbit-{env}-evidence` | `ExtractedField`, `EvidenceEdge`, `Discrepancy` | Stores field provenance & React Flow graph edges |
| **Investigation Service** | `orbit-{env}-investigations` | `InvestigationRun`, `AgentExecutionTrace`, `Finding`, `IdempotencyKey` | Tracks Step Functions & AgentCore run telemetry |
| **Policy Service** | `orbit-{env}-policies` | `PolicyDefinition`, `PolicyEvaluation` | Versioned deterministic rules & evaluation traces |
| **Recommendation Service** | `orbit-{env}-recommendations` | `Recommendation` | Narrative packet & citations constrained by Policy outcome |
| **Approval Service** | `orbit-{env}-approvals` | `ReviewQueueItem`, `ApprovalDecision`, `EvidenceRequest`, `IdempotencyKey` | Human governance records & review queue |
| **Audit Service** | `orbit-{env}-audit-events` | `AuditEvent` | Append-only, hash-chained; IAM `Deny` on `UpdateItem`/`DeleteItem` |
| **Agent Service (Python)** | *None (Stateless)* | Transient AgentCore Runtime session only | **Zero direct DynamoDB access**; uses MCP tools via AgentCore Gateway |

---

## 2. Per-Service Key Designs & Secondary Indexes

### 2.1 `orbit-{env}-suppliers` (Supplier Service)
- `Supplier`: `PK = SUP#<supplier_id>`, `SK = META` | Attributes: `legal_name`, `country_code`, `tax_id`, `reg_no`, `risk_tier`, `onboarding_status`, `version`
- `OnboardingCase`: `PK = CASE#<case_id>`, `SK = META` | Attributes: `supplier_id`, `case_type`, `status`, `priority`, `policy_id`, `policy_version`, `created_by`, `version`, `created_at`, `updated_at`
- `Idempotency`: `PK = IDEMP#<scope>#<key>`, `SK = META` (`ttl_epoch`)
- `AuditOutbox`: `PK = OUTBOX#AUDIT`, `SK = <created_at_utc>#<event_id>` (durable retry buffer when synchronous gRPC audit delivery fails)
- **GSI1 (`ByStatusAndUpdated`)**: `GSI1PK = TYPE#<CASE|SUPPLIER>`, `GSI1SK = <status>#<updated_at>`
- **GSI2 (`BySupplierCases`)**: `GSI2PK = SUP#<supplier_id>`, `GSI2SK = CASE#<created_at>#<case_id>`

### 2.2 `orbit-{env}-documents` (Document Service)
- `DocumentVersion`: `PK = CASE#<case_id>`, `SK = DOC#<document_id>#VER#<000N>` | Attributes: `document_type`, `filename`, `s3_key`, `artifact_s3_prefix`, `sha256`, `mime_type`, `size_bytes`, `page_count`, `status`, `is_active`, `expiry_date`, `version_lock`
- **GSI1 (`ByChecksum`)**: `GSI1PK = SHA256#<sha256>`, `GSI1SK = CASE#<case_id>#DOC#<doc_id>` (duplicate upload detection)
- **GSI2 (`ByExpiryMonth`)**: `GSI2PK = EXPIRY_MONTH#<YYYY-MM>`, `GSI2SK = <expiry_date>#<case_id>#<doc_id>` (scheduled renewal check)

### 2.3 `orbit-{env}-evidence` (Evidence Service)
- `ExtractedField`: `PK = CASE#<case_id>`, `SK = FIELD#<doc_id>#VER#<000N>#<field_name>` | Attributes: `raw_value`, `normalized_value`, `page_number`, `source_excerpt`, `confidence`, `uncertainty_reason`, `is_missing`
- `EvidenceEdge`: `PK = CASE#<case_id>`, `SK = EDGE#<edge_type>#<edge_id>` | Attributes: `source_ref`, `target_ref`, `edge_type` (`CORROBORATES`/`CONTRADICTS`/`EXPIRED_FOR`/`SUPERSEDES`/`SUPPORTS_REQUIREMENT`), `severity`, `explanation`, `confidence`
- `Discrepancy`: `PK = CASE#<case_id>`, `SK = DISC#<discrepancy_id>`

### 2.4 `orbit-{env}-investigations` (Investigation Service)
- `InvestigationRun`: `PK = CASE#<case_id>`, `SK = RUN#<run_id>` | Attributes: `status`, `correlation_id`, `sfn_execution_arn`, `total_tokens`, `estimated_cost_usd`, `started_at`, `completed_at`
- `AgentExecutionTrace`: `PK = CASE#<case_id>`, `SK = EXEC#<run_id>#<seq>#<agent_name>` | Attributes: `agent_name`, `model_id`, `prompt_version`, `input_tokens`, `output_tokens`, `latency_ms`, `cost_usd`, `agentcore_trace_id`, `status`
- `Finding`: `PK = CASE#<case_id>`, `SK = FIND#<run_id>#<finding_id>` | Attributes: `finding_type`, `severity`, `confidence`, `summary`, `evidence_refs[]`, `requires_human_review`

### 2.5 `orbit-{env}-policies` (Policy Service)
- `PolicyDefinition`: `PK = POLICY#<policy_id>`, `SK = VER#<semver>` | Attributes: `name`, `status` (`DRAFT`/`ACTIVE`/`DEPRECATED`), `rules_json`, `checksum_sha256`
- `PolicyEvaluation`: `PK = CASE#<case_id>`, `SK = PEVAL#<run_id>#<eval_id>` | Attributes: `policy_id`, `policy_version`, `outcome` (`ELIGIBLE_FOR_APPROVAL` | `HUMAN_REVIEW_REQUIRED` | `ADDITIONAL_EVIDENCE_REQUIRED` | `BLOCKED_BY_POLICY`), `rule_results[]`, `evaluated_at`
- **GSI1 (`ByPolicyStatus`)**: `GSI1PK = TYPE#POLICY`, `GSI1SK = <status>#<policy_id>#<semver>`

### 2.6 `orbit-{env}-recommendations` (Recommendation Service)
- `Recommendation`: `PK = CASE#<case_id>`, `SK = REC#<run_id>#<rec_id>` | Attributes: `policy_eval_id`, `policy_outcome`, `suggested_action`, `executive_summary`, `key_risks[]`, `citation_refs[]`, `generated_at`

### 2.7 `orbit-{env}-approvals` (Approval Service)
- `ReviewQueueItem`: `PK = QUEUE#<priority>`, `SK = CASE#<created_at>#<case_id>` (or GSI on `APPROVAL_STATUS#PENDING`)
- `ApprovalDecision`: `PK = CASE#<case_id>`, `SK = APPR#<timestamp_iso>#<approval_id>` | Attributes: `decision`, `actor_sub`, `actor_role`, `rationale`, `policy_eval_id`, `acknowledged_findings[]`
- **GSI1 (`ByReviewerQueue`)**: `GSI1PK = QUEUE_STATE#<PENDING|RESOLVED>`, `GSI1SK = <priority>#<updated_at>#<case_id>`

### 2.8 `orbit-{env}-audit-events` (Audit Service — Append-Only)
- `AuditEvent`: `PK = CASE#<case_id>` (or `<RESOURCE_TYPE>#<resource_id>`, e.g., `SUPPLIER#<supplier_id>`), `SK = AUDIT#<timestamp_utc_iso>#<event_id>` | Attributes: `event_id`, `correlation_id`, `actor_type`, `actor_id`, `actor_role`, `source_service`, `action`, `resource_type`, `resource_id`, `previous_state`, `new_state`, `payload_hash`, `prev_event_hash`, `agentcore_trace_id`
- **GSI1 (`ByDateBucket`)**: `GSI1PK = DATE#<YYYY-MM-DD>`, `GSI1SK = <timestamp_utc_iso>#<ulid>`
- **Immutability Enforcement**: IAM task role for `AuditService` allows `dynamodb:PutItem` and `dynamodb:Query` only, with an explicit IAM `Deny` on `dynamodb:UpdateItem` and `dynamodb:DeleteItem`.

---

## 3. Consistency, Concurrency, Backup & Retention

1. **Conditional Writes & Optimistic Concurrency**:
   - Mutable aggregates (`Supplier`, `OnboardingCase`, `DocumentVersion`, `InvestigationRun`) carry an integer `version` attribute updated with `ConditionExpression: "version = :expected"`.
   - Idempotency records use `ConditionExpression: "attribute_not_exists(PK)"` with DynamoDB **TTL** (`ttl_epoch` = 24h–7d).
2. **Eventual Consistency Across Services**:
   - Multi-service mutations (e.g., `ApprovalService` recording approval -> `SupplierService` updating Case status -> `AuditService` recording audit) use synchronous gRPC for critical state guards + EventBridge/SQS with idempotent consumers for asynchronous projections.
3. **Backup, Recovery & Retention**:
   - **PITR (Point-in-Time Recovery)**: Enabled on all 8 DynamoDB tables in `staging` and `prod` (35-day continuous recovery).
   - **S3 Retention**: Versioned document bucket with lifecycle transitions to S3 Standard-IA (90 days) and Glacier Instant Retrieval (365 days) for superseded/closed case documents; incomplete multipart uploads aborted after 1 day.
   - **Audit Retention**: `orbit-{env}-audit-events` retained minimum 7 years (streamed to S3 Object Lock Compliance/Governance archive in Stage 8).
4. **Encryption**: All 8 DynamoDB tables and S3 buckets encrypted at rest using customer-managed AWS KMS CMK (`orbit-{env}-data-cmk`) with annual key rotation enabled.
