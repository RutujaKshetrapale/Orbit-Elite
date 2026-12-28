# Threat Model — ORBIT

**Methodology:** STRIDE-informed threat analysis tailored to `.NET 10` microservices on ECS Fargate, DynamoDB per-service ownership, Python Strands on Amazon Bedrock AgentCore, and `ap-south-1` infrastructure.

---

## Threat Matrix & Mitigations

### T-01: Unauthorized Document Access (Information Disclosure / BOLA)
- **Threat**: An unauthorized user or cross-role actor guesses a `document_id` or S3 key to read confidential vendor banking/tax PDFs.
- **Mitigations**:
  1. S3 Block Public Access enabled; bucket policy enforces TLS and denies non-service principals.
  2. `Document Service` validates Cognito JWT, RBAC role, and `case_id` ownership before issuing a 5-minute presigned `GET` URL.
  3. Download requests emit an `AuditEvent` to `Audit Service`.

### T-02: Malicious File Uploads & Malware (Tampering / DoS)
- **Threat**: Attacker uploads executable masked as `.pdf`, zip-bomb PDF, or malware payload to compromise parsers or exhaust Fargate memory.
- **Mitigations**:
  1. Presigned `PUT` enforces `Content-Type` and `Content-Length <= 25 MB`.
  2. `Document Service` SQS worker validates magic bytes, PDF structure, page limit (<= 100), and quarantine-to-artifacts separation.
  3. Stage 8 enables GuardDuty Malware Protection for S3 before artifact promotion; ECS task memory limits + SQS DLQ (`maxReceiveCount = 3`) isolate poison files.

### T-03: Prompt Injection via Supplier Documents (Integrity / Privilege Escalation)
- **Threat**: Vendor PDF contains hidden instructions attempting to force approval or invoke unauthorized tools.
- **Mitigations**:
  1. Text wrapped in `<untrusted_document_content>` delimiters; no raw PDF binary parsing inside LLMs.
  2. **AgentCore Policy (Cedar)** deterministically blocks unauthorized MCP tools at **AgentCore Gateway**.
  3. Agents have zero approval/policy-override tools; `.NET` `Policy Service` computes outcomes deterministically, and `.NET` `Recommendation Service` enforces policy-outcome consistency.

### T-04: Lateral Movement Across Microservices or Shared DB Tampering
- **Threat**: Compromised container or agent attempts to read/modify another domain's records (e.g., Agent Service writing directly to `orbit-approvals` or `orbit-policies`).
- **Mitigations**:
  1. Strict per-service DynamoDB tables with per-service ECS Task IAM Roles (e.g., `PolicyServiceTaskRole` cannot access `orbit-approvals`).
  2. `Agent Service` on AgentCore Runtime has **zero DynamoDB IAM permissions**—must traverse MCP Gateway + Cedar policies.
  3. VPC Security Groups restrict internal gRPC ports strictly to authorized service security groups.

### T-05: SSRF & Unrestricted Outbound Network Access
- **Threat**: Attacker or prompt injection tricks a backend service or agent into calling AWS IMDS (`169.254.169.254`) or internal metadata/arbitrary external URLs.
- **Mitigations**:
  1. ORBIT accepts zero user-supplied fetch URLs; documents enter solely via S3 presigned uploads.
  2. ECS Fargate tasks use IMDSv2 / ECS Task IAM credentials (never EC2 IMDSv1); AgentCore Runtime microVMs have zero external HTTP fetch tools.

### T-06: Sensitive Information Exposure (PII / Tokens in Logs or Dashboards)
- **Threat**: Tax IDs, IBANs, JWTs, or raw PDF text leak into CloudWatch Logs or frontend errors.
- **Mitigations**:
  1. Structured logger destructuring rules redact `tax_id`, `iban`, `authorization`, `raw_text`, and secrets.
  2. Standardized error envelope returns sanitized codes + `correlation_id` only in Staging/Prod.

### T-07: Unauthorized Approvals & Segregation of Duties Bypass
- **Threat**: Procurement Analyst elevates privileges or Approver approves their own case or a `BLOCKED_BY_POLICY` case.
- **Mitigations**:
  1. Cognito JWT validated at API Gateway AND inside `Approval Service` (`APPROVER` role required).
  2. `Approval Service` queries `Supplier Service` via gRPC to enforce `actor.sub != case.created_by`.
  3. `Approval Service` queries `Policy Service` via gRPC and rejects `APPROVE` (`409 Conflict`) when `outcome == BLOCKED_BY_POLICY` or `ADDITIONAL_EVIDENCE_REQUIRED`.

### T-08: Denial-of-Wallet & Runaway Agent Loops
- **Threat**: Bulk uploads or adversarial inputs trigger unbounded Bedrock/AgentCore consumption.
- **Mitigations**:
  1. API Gateway rate throttling + Step Functions concurrency controls + `Investigation Service` pre-run token budget checks (`MAX_RUN_TOKENS = 80,000`).
  2. Strands `max_turns = 5` and AgentCore Runtime session timeout (`120s`).
  3. AWS Budgets alerts + CloudWatch token/invocation alarms.

### T-09: Audit Log Tampering & Duplicate Event Processing
- **Threat**: Insider alters historical approval/investigation audit records, or duplicate SQS/API retries corrupt state.
- **Mitigations**:
  1. `Audit Service` IAM role explicitly denies `dynamodb:UpdateItem` and `dynamodb:DeleteItem`; hash-chaining (`payload_hash` + `prev_event_hash`) detects tampering; Stage 8 archives to S3 Object Lock.
  2. `Idempotency-Key` conditional DynamoDB writes + optimistic concurrency (`version`) + SQS DLQs prevent duplicate mutations.

### T-10: Supply Chain & Container Vulnerabilities
- **Threat**: Vulnerable NuGet/PyPI/npm dependency or compromised container base image enters ECS Fargate or AgentCore Runtime.
- **Mitigations**:
  1. Automated NuGet/pip/npm vulnerability scanning in GitHub Actions.
  2. Non-root chiseled `.NET 10` runtime images scanned via ECR/Trivy before deployment; OIDC CI/CD authentication with no long-lived AWS keys.
