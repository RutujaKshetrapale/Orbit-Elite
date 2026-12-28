# Implementation Roadmap — ORBIT (Stages 0–10)

Every stage builds incrementally from local Docker Compose parity (Stages 1–7, **\$0 AWS spend**) before deploying to `ap-south-1` (Mumbai) in Stage 8+.

---

## Stage 0: Product Discovery & Architecture Finalization *(Current Stage)*
- **Deliverables**: Complete finalized `ORBIT/docs/` suite (`technology-stack.md`, PRD, workflows, personas, system/component/data-flow/DB/AgentCore/security/threat-model docs, OpenAPI 3.1, engineering docs, `ADR-001`–`ADR-006`, roadmap).

## Stage 1: Local Foundation & Core .NET 10 Microservices Skeleton
- **Prerequisites**: Stage 0 approved.
- **Tasks**:
  - Scaffold `services/Orbit.BuildingBlocks/` (`.proto` contracts, `CorrelationId`, structured logging, error envelope, resilience policies) and initial `.NET 10 LTS` services (`SupplierService`, `AuditService`) with `FluentValidation` and `xUnit`.
  - Scaffold `frontend/` (React + TypeScript + Vite + Tailwind CSS + shadcn/ui shell).
  - Create `docker-compose.yml` with `dynamodb-local` and mocked AWS adapters.
  - Configure GitHub Actions `ci.yml` (`dotnet test`, `dotnet format`, `tsc`, `vitest`).
- **Deliverables**: Runnable local `SupplierService`, `AuditService`, `DynamoDB Local`, React shell, and green CI.

## Stage 2: Document Service & Enterprise Ingestion
- **Prerequisites**: Stage 1 complete.
- **Tasks**:
  - Implement `DocumentService` (`.NET 10 LTS`) with its own `orbit-local-documents` table and local S3 adapter (plus real `Amazon.S3` adapter).
  - Implement presigned upload/download URLs, magic-byte & PDF structural validation, SHA-256 deduplication, version chains (`VER#000N`), and sanitized text/image artifact generation.
  - Build frontend Document Upload dropzone, Version list, and preview drawer.
- **Deliverables**: End-to-end local document upload -> validation -> artifact creation -> UI preview.

## Stage 3: Evidence Service & Document Intelligence (Python Strands)
- **Prerequisites**: Stage 2 complete.
- **Tasks**:
  - Implement `EvidenceService` (`.NET 10 LTS`, `orbit-local-evidence` table + gRPC server).
  - Scaffold `agents/orbit-agent-service/` (Python 3.12+ + **AWS Strands Agents SDK**) with `MockBedrockModel` and local MCP tool adapters.
  - Implement **Agent 1 (Document Intelligence Agent)** extracting fields with `page_number`, `source_excerpt`, `confidence`, `uncertainty_reason`, and `is_missing` flags, persisted via `EvidenceService`.
  - Build frontend Extracted Fields Inspector with citation navigation.
- **Deliverables**: Sample vendor PDFs extracted locally via Strands + `MockBedrockModel` with verifiable citations.

## Stage 4: Investigation Service & Multi-Agent Orchestration
- **Prerequisites**: Stage 3 complete.
- **Tasks**:
  - Implement `InvestigationService` (`.NET 10 LTS`, `orbit-local-investigations` table, Case Dossier parallel gRPC BFF).
  - Implement Strands **Investigation Coordinator**, **Compliance Investigation**, **Policy Analysis**, and **Recommendation** agents with `<untrusted_document_content>` isolation, `max_turns = 5`, and token/cost telemetry.
  - Define AWS Step Functions state machine model and local workflow runner parity.
  - Build frontend Investigation Timeline & Findings panel (`Recharts` telemetry).
- **Deliverables**: End-to-end local multi-agent investigation creating `Finding` and `AgentExecutionTrace` records.

## Stage 5: Evidence Relationship Intelligence & React Flow Visualization
- **Prerequisites**: Stage 4 complete.
- **Tasks**:
  - Implement `.NET` deterministic normalizers (entity names, tax IDs, ISO dates, IBANs) inside `EvidenceService`.
  - Implement Strands **Evidence Verification Agent** generating `CORROBORATES`, `CONTRADICTS`, `EXPIRED_FOR`, `SUPERSEDES` edges persisted in `EvidenceService`.
  - Build interactive **React Flow** Evidence Relationship Graph and side-by-side Discrepancy Matrix in the frontend.
- **Deliverables**: Interactive React Flow graph highlighting cross-document contradictions and expiries with PDF citations.

## Stage 6: Policy Service, Recommendation Service & Approval Governance
- **Prerequisites**: Stage 5 complete.
- **Tasks**:
  - Implement `PolicyService` (`.NET 10 LTS`, `orbit-local-policies`) with deterministic versioned rules producing the 4 controlled outcomes.
  - Implement `RecommendationService` (`.NET 10 LTS`) enforcing hard policy-outcome consistency guards on Agent 6 outputs.
  - Implement `ApprovalService` (`.NET 10 LTS`) with Cognito/mock JWT RBAC, gRPC SoD check against `SupplierService`, gRPC `BLOCKED_BY_POLICY` rejection (`409`), and sync `AuditService` gRPC durability.
  - Build frontend Reviewer Queue, Policy Checklist, Approval Governance Modal, and Audit Timeline.
- **Deliverables**: Complete end-to-end local governance loop passing >= 90% xUnit coverage on Policy & Approval invariants.

## Stage 7: AWS CDK Infrastructure & Container Packaging (Offline Synth)
- **Prerequisites**: Stage 6 complete.
- **Tasks**:
  - Author `infra/cdk/` TypeScript stacks targeting `ap-south-1`: VPC, Private ALB, Cloud Map, Cognito, KMS, 8 DynamoDB tables, S3, EventBridge, SQS/DLQs, 8 ECS Fargate services, Step Functions, and Bedrock AgentCore Runtime/Gateway/Cedar Policy constructs.
  - Create Dockerfiles for all 8 `.NET 10` services (chiseled non-root images) and `orbit-agent-service`; validate full `docker-compose` end-to-end run + `cdk synth` + `cdk-nag` + Trivy scans locally.
- **Deliverables**: Synthesized CDK templates, scanned Docker images, zero AWS spend yet.

## Stage 8: `ap-south-1` AWS Deployment, AgentCore Live & Security Hardening
- **Prerequisites**: Stage 7 complete, AWS account ready, **AWS Budgets configured**, and `ap-south-1` Bedrock model + AgentCore quotas verified.
- **Tasks**:
  - Bootstrap and deploy CDK stacks to `dev`/`staging` in `ap-south-1`.
  - Enable live Amazon Bedrock models (Nova/Claude) and Bedrock AgentCore Runtime/Gateway/Identity/Cedar Policy/Observability.
  - Enable GuardDuty S3 Malware Protection, S3 Object Lock audit archive, and automated nightly `dev` Fargate shutdown schedule.
  - Execute live adversarial prompt-injection, Cedar policy deny, and IAM isolation tests.
- **Deliverables**: Live `staging` environment in `ap-south-1` passing security & AgentCore verification.

## Stage 9: CI/CD Automation, Performance Benchmarking & Chaos Recovery
- **Prerequisites**: Stage 8 complete.
- **Tasks**:
  - Activate GitHub Actions OIDC per-service independent deployment workflows (`deploy-service.yml`) with manual `prod` gate.
  - Run `k6`/`Locust` benchmarks against `staging` in `ap-south-1` to establish real p50/p95/p99 baselines; tune Fargate CPU/memory and gRPC deadlines based on measured data.
  - Run SQS DLQ poison-message drills and Step Functions failure re-drive tests; run Playwright E2E suite.
- **Deliverables**: Verified performance benchmark report, automated OIDC CI/CD, and tested recovery runbooks.

## Stage 10: Final Product Experience, Documentation & `v1.0.0` Release
- **Prerequisites**: Stage 9 complete.
- **Tasks**:
  - Polish React Flow & Recharts UX, accessibility, keyboard navigation, and Auditor audit-export workflows.
  - Update architecture docs with as-built `ap-south-1` metrics and operational runbooks.
  - Tag `v1.0.0` release.
- **Deliverables**: Production-ready ORBIT `v1.0.0` platform.
