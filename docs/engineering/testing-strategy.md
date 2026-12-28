# Testing, Reliability & Performance Strategy — ORBIT

ORBIT combines automated functional/security verification with explicit reliability controls and benchmark-driven performance testing—without claiming unverified throughput or latency numbers prior to load testing.

---

## 1. Automated Test Pyramid

| Layer | Technology | Scope | Execution Cadence |
|---|---|---|---|
| **.NET Unit Tests** | **xUnit** + FluentAssertions / NSubstitute | Domain invariants, state machine, FluentValidation, deterministic `PolicyService` rules, Recommendation policy-outcome guard | Every commit / PR |
| **.NET Integration Tests** | **xUnit** + `WebApplicationFactory` + DynamoDB Local | REST & gRPC contract tests, optimistic concurrency, idempotency, RBAC/SoD enforcement | Every PR |
| **Python Agent Tests** | **pytest** + MockBedrock / Mock MCP | Strands agent structured outputs, prompt-injection isolation, iteration/token budget caps | Every PR |
| **Frontend Tests** | **Vitest** + React Testing Library + Playwright | Case Workspace, React Flow evidence graph rendering, Recharts dashboards, Approval Modal guards | Every PR / Pre-release |
| **Security & Static Scans** | `dotnet list package --vulnerable`, `pip-audit`, `npm audit`, Trivy, `cdk-nag` | Dependency CVEs, non-root container scans, IAM/CDK compliance | Every PR / Image build |

---

## 2. Reliability Engineering Controls

1. **Health Checks (Readiness & Liveness)**:
   - Every `.NET 10` service exposes `GET /health/live` (process liveness), `GET /health/ready` (verifies DynamoDB table describe / S3 / downstream readiness), and `Grpc.AspNetCore.HealthChecks` (`Check`/`Watch`) for ECS Service Connect & ALB target group health probes.
2. **Timeouts & Cancellation**:
   - Every ASP.NET Core endpoint and gRPC client enforces `CancellationToken` propagation.
   - Internal gRPC calls default to `1.5s–3.0s` deadlines; Investigation Dossier BFF uses `2.5s` overall fan-out timeout.
3. **Bounded Retries & Circuit Breakers**:
   - Polly v8 retries **idempotent reads only** (max 2 retries with jitter). Non-idempotent mutations rely on explicit `Idempotency-Key` headers rather than blind retries.
   - Circuit breakers open after 5 consecutive downstream faults (`30s` break duration), returning graceful degradation warnings on non-critical dossier widgets while failing closed on security-critical paths (`PolicyService`, `ApprovalService`).
4. **Dead-Letter Queues & Failure Recovery**:
   - SQS queues (`orbit-{env}-doc-validation-q`, `orbit-{env}-audit-events-q`) configure `maxReceiveCount = 3` -> DLQ + CloudWatch Alarm.
   - Step Functions implements exponential backoff retries and catch blocks transitioning failed runs cleanly for operator re-drive.
5. **Distributed Tracing, Correlation IDs & Structured Logs**:
   - `X-Correlation-ID` propagates across API Gateway -> ALB -> `.NET` REST/gRPC -> SQS/EventBridge -> Step Functions -> AgentCore Observability (`trace_id`).

---

## 3. Performance, Database & Queue Optimization

> **Policy on Performance Claims**: No production latency or RPS SLA is guaranteed until verified via Stage 9 load tests against deployed `ap-south-1` infrastructure. Below are **design targets and test methodologies** to be benchmarked in Stage 9.

- **Design Targets (To Be Benchmarked)**:
  - Interactive CRUD / Queue APIs: target p95 `< 350 ms` (warm Fargate tasks).
  - Investigation Dossier BFF (`GET /cases/{id}/dossier`): target p95 `< 700 ms` via parallel gRPC fan-out across 6 services.
- **Database Access Optimization**:
  - Single-partition `Query` per service (e.g., `PK = CASE#<id>` in `orbit-evidence` fetches all fields and graph edges in one round trip—zero table `Scan` operations).
  - Checksum (`GSI1 ByChecksum`) and expiry bucket (`GSI2 ByExpiryMonth`) avoid full-table scans.
- **Queue & Concurrency Monitoring**:
  - CloudWatch alarms on SQS `ApproximateAgeOfOldestMessage`, DLQ depth `> 0`, DynamoDB `ThrottledRequests`, ALB `HTTPCode_Target_5XX_Count`, and `/AWS/Bedrock-AgentCore` latency/deny decisions.
- **Load Testing (Stage 9)**:
  - Execute `k6` / `Locust` synthetic load profiles in `staging` (`ap-south-1`) covering concurrent presigned uploads, Case Dossier reads, and 5-document Step Functions + AgentCore investigation bursts, publishing measured p50/p95/p99 baselines before `v1.0.0`.
