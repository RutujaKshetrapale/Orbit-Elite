# System Architecture — ORBIT

**Architecture Style:** Event-Driven Microservices (.NET 10 LTS on ECS Fargate) + Isolated Python Strands AI Layer (Bedrock AgentCore)  
**Target AWS Region:** `ap-south-1` (Mumbai) | **IaC:** AWS CDK (TypeScript)  
**Local Development Parity:** Docker Compose (8 .NET services + Python Strands Agent service + DynamoDB Local + LocalStack/Mock Adapters)

---

## 1. High-Level Architecture Overview

ORBIT separates deterministic enterprise business services from probabilistic AI reasoning across five planes:
1. **Presentation Plane**: React + TypeScript + Vite + Tailwind CSS + shadcn/ui SPA featuring **React Flow** (Evidence Graph) and **Recharts** (Compliance/Telemetry Dashboards).
2. **Ingress & Security Plane**: Amazon API Gateway (Cognito JWT Authorizer, throttling, WAF) -> VPC Link -> Private Application Load Balancer (ALB) routing `/api/v1/*` to independent ECS Fargate microservices.
3. **Core Business Microservices Plane (.NET 10 LTS on ECS Fargate)**: Eight independently deployable ASP.NET Core services (`Supplier`, `Document`, `Evidence`, `Investigation`, `Policy`, `Recommendation`, `Approval`, `Audit`) communicating synchronously via **gRPC** (ECS Service Connect) and asynchronously via **EventBridge + SQS**.
4. **AI Agent Plane (Python + Strands on Amazon Bedrock AgentCore)**: One isolated `Agent Service` running on **AgentCore Runtime** (microVMs), accessing tools strictly via **MCP** through **AgentCore Gateway**, authenticated via **AgentCore Identity + IAM**, governed by **AgentCore Policy (Cedar)**, and monitored via **AgentCore Observability**.
5. **Orchestration & Persistence Plane**: **AWS Step Functions** coordinates end-to-end business workflows; each `.NET` service owns dedicated **Amazon DynamoDB** table(s); **Amazon S3** stores encrypted document binaries; KMS, Secrets Manager, CloudWatch, and CloudTrail provide encryption and governance.

---

## 2. System Architecture Diagram

```mermaid
flowchart TB
    User[Enterprise Users\nAnalyst / Reviewer / Approver / Auditor] -->|HTTPS + Cognito JWT| SPA[React + TS + Vite SPA\nTailwind + shadcn/ui + React Flow + Recharts]
    SPA -->|HTTPS REST /api/v1/*| APIGW[Amazon API Gateway\nCognito Authorizer + Throttling]
    SPA -->|Presigned PUT / GET| S3Docs[(Amazon S3\nDocs & Artifacts\nSSE-KMS)]

    APIGW -->|VPC Link| ALB[Private ALB\nPath Routing]

    subgraph ECS["Amazon ECS on AWS Fargate (.NET 10 LTS Services)"]
        SUP[Supplier Service\nREST + gRPC]
        DOC[Document Service\nREST + gRPC + SQS Worker]
        EVD[Evidence Service\nREST + gRPC]
        INV[Investigation Service\nREST + gRPC]
        POL[Policy Service\nREST + gRPC]
        REC[Recommendation Service\nREST + gRPC]
        APR[Approval Service\nREST + gRPC]
        AUD[Audit Service\nREST + gRPC + SQS Worker]
    end

    ALB --> SUP
    ALB --> DOC
    ALB --> EVD
    ALB --> INV
    ALB --> POL
    ALB --> REC
    ALB --> APR
    ALB --> AUD

    SUP <-->|gRPC + Cloud Map| INV
    INV <-->|gRPC| EVD
    INV <-->|gRPC| POL
    INV <-->|gRPC| REC
    APR <-->|gRPC| POL
    APR <-->|gRPC| SUP
    APR -->|gRPC Sync Critical Audit| AUD

    S3Docs -->|ObjectCreated| EB[Amazon EventBridge]
    ECS -->|Domain Events| EB
    EB -->|Doc Events| DocQ[SQS + DLQ] --> DOC
    EB -->|Audit Events| AudQ[SQS + DLQ] --> AUD

    INV -->|StartExecution| SFN[AWS Step Functions\nBusiness Workflow Orchestrator]
    SFN -->|Orchestrate Steps| DOC
    SFN -->|Orchestrate Steps| EVD
    SFN -->|Orchestrate Steps| POL
    SFN -->|Invoke Reasoning| ACR[Amazon Bedrock AgentCore Runtime\nPython + AWS Strands SDK]

    ACR -->|Model Inference| Bedrock[Amazon Bedrock\nNova / Claude]
    ACR -->|MCP over HTTPS| ACG[AgentCore Gateway\nIdentity + Cedar Policy]
    ACG -->|Authorized MCP Tools| ECS
    ACG -->|Read Sanitized Artifacts| S3Docs
    ACR -->|OTel Traces & Metrics| ACO[AgentCore Observability\nCloudWatch]
```

---

## 3. Microservice Boundaries & Critical Review

| # | Service | Runtime | Owned Data Store | Primary Responsibilities | Explicit Exclusions |
|---|---|---|---|---|---|
| 1 | **Supplier Service** | .NET 10 ECS | `orbit-{env}-suppliers` | Supplier profiles, onboarding cases (`Case` aggregate root & lifecycle status), risk tier | Never stores raw docs, extracted fields, or policy rules |
| 2 | **Document Service** | .NET 10 ECS | `orbit-{env}-documents` + S3 | Presigned upload/download URLs, magic-byte/structural validation, versioning (`VER#000N`), sanitized artifact rendering | Never executes AI reasoning or approval logic |
| 3 | **Evidence Service** | .NET 10 ECS | `orbit-{env}-evidence` | `ExtractedField` persistence with provenance, deterministic normalizers, `EvidenceEdge` graph & discrepancies | Never sets final policy outcome |
| 4 | **Investigation Service** | .NET 10 ECS | `orbit-{env}-investigations` | `InvestigationRun` lifecycle, Step Functions execution triggers, `Finding` records, agent cost telemetry, Case Dossier BFF read aggregator | Never stores Supplier master or evaluates Policy rules directly |
| 5 | **Policy Service** | .NET 10 ECS | `orbit-{env}-policies` | Versioned deterministic compliance rules, `PolicyEvaluation` engine, authoritative outcome emission | Never calls Bedrock or lets AI override rule verdicts |
| 6 | **Recommendation Service** | .NET 10 ECS | `orbit-{env}-recommendations` | Persists explainable `Recommendation` packets; enforces hard guard that recommendations cannot contradict `PolicyService` outcome | Never decides case approval |
| 7 | **Approval Service** | .NET 10 ECS | `orbit-{env}-approvals` | Human review queue projection, `APPROVE`/`REJECT`/`REQUEST_ADDITIONAL_EVIDENCE`, RBAC & SoD enforcement | Never executes without Cognito human JWT; rejects `BLOCKED_BY_POLICY` approvals |
| 8 | **Audit Service** | .NET 10 ECS | `orbit-{env}-audit-events` | Append-only, hash-chained `AuditEvent` store consuming EventBridge/SQS & sync gRPC critical writes | Never exposes Update or Delete APIs; IAM denies mutations |
| 9 | **Agent Service** | Python / AgentCore | Stateless (Runtime microVM) | 6 specialized Strands agents for extraction, cross-check, compliance investigation, policy analysis, coordination, recommendation drafting | **Zero direct DynamoDB access**; zero approval authority |

### Critical Boundary Analysis (Avoiding Nano-Services & Overlapping Ownership)
- **Case State Ownership**: `Supplier Service` owns the `OnboardingCase` status state machine, transitioning it via authenticated gRPC commands triggered by `Investigation Service`, `Step Functions`, or `Approval Service`. No two services directly write to the same status record.
- **Why Separate `Evidence`, `Policy`, and `Recommendation`?**: `Evidence` owns *factual claims and graph edges*; `Policy` owns *deterministic legal/compliance invariants*; `Recommendation` owns *human-facing narrative synthesis*. Keeping `Policy` isolated guarantees zero AI contamination of compliance gates.
- **Case Dossier Read Aggregation**: To avoid forcing the frontend to make 8 separate REST calls per page load, `Investigation Service` exposes `GET /api/v1/cases/{case_id}/dossier`, executing bounded parallel gRPC calls (with `1.5s` deadlines and partial-degradation flags) across `Supplier`, `Document`, `Evidence`, `Policy`, `Recommendation`, and `Approval`.

---

## 4. Service Communication Architecture

```mermaid
flowchart LR
    Client[React SPA] -->|1. HTTPS REST + Cognito JWT| APIGW[API Gateway]
    APIGW -->|VPC Link| SvcA[.NET Service A]
    SvcA -->|2. Internal Sync: gRPC HTTP/2\nService Connect + Deadlines + Polly| SvcB[.NET Service B]
    SvcA -->|3. Async Domain Event| EB[EventBridge]
    EB -->|Durable Queue| SQS[Amazon SQS + DLQ]
    SQS -->|Idempotent Consumer| SvcC[.NET Service C]
    SvcA -->|4. Workflow| SFN[Step Functions]
    SFN -->|Invoke| AC[Bedrock AgentCore Runtime]
    AC -->|5. MCP Tools| GW[AgentCore Gateway + Cedar Policy]
    GW -->|Scoped REST/gRPC Adapter| SvcB
```

1. **External Sync (REST over HTTPS)**: API Gateway validates Cognito JWTs; backend ASP.NET Core services independently verify JWT claims and resource/RBAC authorization on every endpoint.
2. **Internal Sync (gRPC over HTTP/2)**: Used strictly for low-latency point-to-point reads/validations (e.g., `Approval -> Policy` check before approving, `Investigation -> Supplier` status check). Enforces explicit deadlines (`1.5s–3s`), `CancellationToken`, internal service-to-service auth, bounded retries (on idempotent reads only), and circuit breakers. Synchronous multi-hop chains (> 2 hops) are prohibited.
3. **Asynchronous Event-Driven (EventBridge + SQS)**: Used for S3 upload validation, domain state notifications, audit logging, and cross-service eventual consistency with DLQs (`maxReceiveCount = 3`) and schema versioning (`event_version: "1.0"`).

---

## 5. AWS Service Responsibilities

| Service | Responsibility in ORBIT (`ap-south-1`) |
|---|---|
| **Amazon API Gateway** | TLS termination, Cognito JWT validation, rate limiting/throttling, VPC Link to Private ALB |
| **Amazon ECS + AWS Fargate** | Serverless container hosting for all 8 `.NET 10 LTS` microservices with independent scaling & task IAM roles |
| **Bedrock AgentCore Runtime** | Serverless microVM execution for the Python Strands `Agent Service` |
| **Bedrock AgentCore Gateway / Identity / Policy / Observability** | Centralized MCP tool proxy, workload identity, Cedar deterministic tool policies, and OTel/CloudWatch monitoring |
| **Amazon Bedrock** | Managed foundation model inference (Amazon Nova / Anthropic Claude per `ap-south-1` availability) |
| **AWS Step Functions** | Durable orchestration of onboarding, document pipeline, investigation, policy evaluation, approval wait/resume, retries & recovery |
| **Amazon S3** | SSE-KMS encrypted, versioned private buckets for raw documents and sanitized extracted artifacts |
| **Amazon DynamoDB** | Service-owned tables (`On-Demand`), conditional writes, optimistic concurrency, PITR |
| **Amazon EventBridge & SQS** | Schema-versioned event routing, durable queues, DLQs, poison-message isolation |
| **Cognito, KMS, Secrets Manager, CloudWatch, CloudTrail, IAM** | Identity, CMK encryption, secret storage, structured logs/metrics, API audit trail, least-privilege permissions |
