# Stage Acceptance Criteria — ORBIT

No stage may be marked complete until **all** its acceptance criteria are verified by automated checks or observable demos.

---

### Stage 0 — Product Discovery & Architecture Finalization
- [x] Finalized technology stack documented ([technology-stack.md](../architecture/technology-stack.md)) including `.NET 10 LTS`, Python Strands + Bedrock AgentCore, ECS Fargate, AWS CDK, and `ap-south-1` verification notes.
- [x] All 8 `.NET` microservices + 1 Python `Agent Service` boundaries, independent DynamoDB tables, REST/gRPC/EventBridge communication patterns, and ADRs (`ADR-001`–`ADR-006`) documented consistently.
- [x] Zero application source code, dependencies, or AWS resources created.

### Stage 1 — Local Foundation & Core .NET 10 Skeleton
- [ ] `SupplierService` and `AuditService` build on `net10.0` with `TreatWarningsAsErrors` and pass `xUnit` tests.
- [ ] `GET /health/live` and `GET /health/ready` return `200 OK`; `Grpc.AspNetCore.HealthChecks` responds `SERVING`.
- [ ] Creating a Supplier/Case persists to `orbit-local-suppliers` (DynamoDB Local) and appends an `AuditEvent` to `orbit-local-audit-events`.
- [ ] React + Vite + Tailwind + shadcn/ui shell builds cleanly; CI `ci.yml` passes.

### Stage 2 — Document Service & Ingestion
- [ ] Presigned upload URL enforces MIME and <= 25 MB; invalid magic bytes or encrypted PDFs transition to `VALIDATION_FAILED`.
- [ ] Re-uploading a document increments version (`VER#0002`) while retaining `VER#0001`.
- [ ] Duplicate SQS/upload events with matching `ETag`/`Idempotency-Key` are safely ignored.

### Stage 3 — Evidence Service & Document Intelligence
- [ ] `Document Intelligence Agent` (Python Strands + `MockBedrockModel`) outputs structured extractions persisted via `EvidenceService` with `page_number`, `confidence`, `uncertainty_reason`, and `is_missing`.
- [ ] Frontend Extracted Fields Inspector jumps to cited page numbers.

### Stage 4 — Investigation Service & Multi-Agent Orchestration
- [ ] `InvestigationService` Dossier BFF aggregates parallel gRPC responses within configured `2.5s` timeout budget and handles graceful degradation.
- [ ] Strands agents execute with prompt-injection XML delimiters, `max_turns = 5`, and token/cost telemetry persisted in `orbit-local-investigations`.

### Stage 5 — Evidence Relationship Intelligence
- [ ] Mismatched legal entity names or tax IDs create `CONTRADICTS` edges (`HIGH` severity) in `orbit-local-evidence`.
- [ ] Expired certificates create `EXPIRED_FOR` edges.
- [ ] **React Flow** renders the interactive Evidence Graph and side-by-side Discrepancy Matrix.

### Stage 6 — Policy Service, Recommendation Service & Approvals
- [ ] `PolicyService` xUnit golden suite verifies all 4 deterministic outcomes (`ELIGIBLE_FOR_APPROVAL`, `HUMAN_REVIEW_REQUIRED`, `ADDITIONAL_EVIDENCE_REQUIRED`, `BLOCKED_BY_POLICY`).
- [ ] `RecommendationService` rejects any AI recommendation attempting to recommend approval when `PolicyService` returns `BLOCKED_BY_POLICY`.
- [ ] `ApprovalService` enforces `APPROVER` RBAC, gRPC SoD (`actor != created_by`), and `409 Conflict` on `BLOCKED_BY_POLICY`.

### Stage 7 — AWS CDK & Container Packaging (Offline)
- [ ] `cdk synth` and `cdk-nag` pass cleanly for all `ap-south-1` stacks without deploying.
- [ ] All 8 `.NET 10` chiseled Docker images and Python Strands image build and pass Trivy CVE scans.
- [ ] Full local `docker-compose` end-to-end onboarding scenario passes.

### Stage 8 — `ap-south-1` Deployment & Security Hardening
- [ ] AWS Budgets alerts active AND Bedrock model + AgentCore quotas verified in `ap-south-1` before provisioning.
- [ ] AgentCore Policy (Cedar) deterministically denies unauthorized MCP tool calls (`DenyDecisions` recorded in `/AWS/Bedrock-AgentCore`).
- [ ] IAM test confirms `AuditService` receives `AccessDenied` on `UpdateItem`/`DeleteItem` against `orbit-staging-audit-events`, and `Agent Service` has zero direct DynamoDB access.
- [ ] Nightly `dev` Fargate scale-to-zero schedule verified.

### Stage 9 — CI/CD & Performance Benchmarking
- [ ] GitHub Actions OIDC independent per-service deployment passes in `staging` with manual `prod` gate.
- [ ] `k6`/`Locust` load test benchmarks published for `ap-south-1` (no unverified latency claims).
- [ ] SQS DLQ poison-message drill and Step Functions failure re-drive succeed.

### Stage 10 — Final Release (`v1.0.0`)
- [ ] Recharts operational/cost dashboards and React Flow evidence views pass accessibility and E2E Playwright smoke tests.
- [ ] Operational runbooks and as-built `ap-south-1` documentation finalized.
