# ORBIT — Finalized Technology Stack & Platform Specification

**Stage:** Architecture Finalization (Pre-Implementation)  
**Target AWS Region:** `ap-south-1` (Asia Pacific — Mumbai)  
**Infrastructure as Code:** AWS CDK (TypeScript)

---

## 1. Authoritative Stack Matrix

| Layer | Technology | Version / Runtime | Architectural Role & Justification |
|---|---|---|---|
| **Frontend UI** | React + TypeScript + Vite | React 18/19, TS 5.x, Vite | Fast modern SPA build toolchain for enterprise reviewer dashboards |
| **Styling & Components** | Tailwind CSS + shadcn/ui | Tailwind v3/v4, shadcn/ui | Accessible, composable, zero-runtime-bloat enterprise UI primitives |
| **Visualizations** | React Flow + Recharts | Latest stable | React Flow renders interactive Evidence Relationship Graphs; Recharts renders compliance/cost/SLA telemetry charts |
| **Core Backend Services** | C# + ASP.NET Core Web API | **.NET 10 LTS** (Released Nov 11, 2025; EOS Nov 14, 2028) | 8 independent business microservices with strict domain/data ownership, strong typing, native OpenAPI, and high-throughput gRPC |
| **Backend Validation & Testing** | FluentValidation + xUnit | Latest .NET 10 compatible | Expressive, testable request/command validation; standard .NET unit/integration test runner |
| **Internal Sync Transport** | gRPC (`Grpc.AspNetCore`) | HTTP/2 + Protobuf | Strongly typed, deadline-enforced synchronous communication between .NET services via ECS Service Connect |
| **Backend Compute** | Amazon ECS with AWS Fargate | Serverless containers | Independent deployment and scaling per .NET microservice without Kubernetes/EKS operational overhead |
| **AI Agent Layer** | Python + AWS Strands Agents SDK | Python 3.12+, `strands-agents` | Hosts the 6 specialized reasoning agents strictly isolated from authoritative business logic and DBs |
| **AI Model Platform** | Amazon Bedrock | Amazon Nova / Anthropic Claude | Managed foundation model inference (subject to `ap-south-1` model/inference-profile verification) |
| **Agent Infrastructure** | Amazon Bedrock AgentCore | Runtime, Gateway, Identity, Policy, Observability | Isolated microVM execution, MCP tool discovery/routing, workload identity, deterministic Cedar tool policies, OTel observability |
| **Agent Tool Protocol** | Model Context Protocol (MCP) | Standard MCP over HTTP/SSE | Standardized, schema-driven tool interface between Strands agents and AgentCore Gateway targets |
| **Workflow Orchestration** | AWS Step Functions | Standard Workflows | End-to-end orchestration for supplier onboarding, document processing, investigation, policy evaluation, approval, and recovery |
| **Async Messaging & Events** | Amazon SQS + Amazon EventBridge | Managed queues + event bus | Durable decoupled delivery, DLQs, domain event routing, and schema-versioned integration |
| **Primary Database** | Amazon DynamoDB | Per-service tables (On-Demand) | Independent table ownership per microservice (`suppliers`, `documents`, `evidence`, `investigations`, `policies`, `recommendations`, `approvals`, `audit-events`) |
| **Object Storage** | Amazon S3 | SSE-KMS + Versioning | Private encrypted storage for raw supplier documents and sanitized extracted artifacts |
| **Identity & Security** | Amazon Cognito, AWS KMS, Secrets Manager, AWS IAM | Managed security services | OIDC/JWT user auth, CMK encryption, secret rotation, least-privilege IAM task roles |
| **Observability** | Amazon CloudWatch + AWS CloudTrail | Logs, Metrics, OTel, Audit | Structured JSON logs, correlation IDs, `/AWS/Bedrock-AgentCore` metrics, AWS API auditing |
| **IaC & CI/CD** | AWS CDK (TypeScript) + GitHub Actions + Docker | CDK v2, OIDC federation | Type-safe cloud infrastructure definitions and independent per-service container pipelines |

---

## 2. Explicit Non-Additions & Lifecycle Rules

- **No Unjustified Infrastructure**: ORBIT intentionally excludes Kubernetes/EKS, Istio/service mesh, Amazon Neptune, Redis/ElastiCache, Apache Kafka/MSK, and n8n from the active stack. If future scale or graph traversal depth exceeds DynamoDB adjacency queries, Neptune or caching may be proposed via a formal ADR.
- **.NET Runtime Policy**: Pin strictly to **.NET 10 LTS** with latest security patches. Do **not** auto-upgrade to a Standard-Term Support (STS) release (e.g., .NET 11 STS) without an explicit ADR reviewing support lifecycle and container base image security.
- **Python Scope Boundary**: Python is restricted **exclusively** to the AI Agent Service (`Agent Service` on Bedrock AgentCore Runtime) and MCP tool adapters if needed. All business rules, policy evaluation, supplier state, and approvals live in C# / .NET 10 services.

---

## 3. Regional Verification Summary (`ap-south-1` — Mumbai)

Based on current official AWS documentation (verified Dec 2026; must be re-verified in the target AWS account console prior to Stage 8 deployment):

| Capability | Status in `ap-south-1` (Mumbai) | Notes & Verification Action Required |
|---|---|---|
| **ECS Fargate, API Gateway, DynamoDB, S3, SQS, EventBridge, Step Functions, Cognito, KMS, Secrets Manager, CloudWatch, CloudTrail** | Fully supported | Standard regional AWS services in `ap-south-1` |
| **Amazon Bedrock AgentCore (Runtime, Gateway, Identity, Policy/Cedar, Observability)** | Supported | Control plane (`bedrock-agentcore-control.ap-south-1.amazonaws.com`) and VPC AZs (`aps1-az1`..`aps1-az3`) supported. Note: Certain AgentCore Policy/Evaluation inference steps may use cross-region inference workflows; verify exact data residency behavior in AWS Console. |
| **Amazon Bedrock Models — Amazon Nova (`nova-pro`, `nova-lite`, `nova-micro`)** | Natively supported in `ap-south-1` | Single-region inference available directly in Mumbai |
| **Amazon Bedrock Models — Anthropic Claude** | Available via Cross-Region Inference | Accessible from `ap-south-1` via India in-country cross-region inference (`ap-south-1` / `ap-south-2` Hyderabad) or global inference profiles; verify specific model IDs and account model access enablement before Stage 8 |

---

## 4. Assumptions Requiring Pre-Deployment Verification

1. **AWS Account & Bedrock Model Access**: Confirm Anthropic Claude / Amazon Nova model access requests and service quotas (TPM/RPM) in `ap-south-1` once the AWS account is created.
2. **AgentCore VPC & Private Link Pricing/Routing**: Confirm whether AgentCore Gateway targets communicate with internal `.NET` ECS services via private VPC integration or API Gateway private endpoints in `ap-south-1`.
3. **API Gateway -> Private ALB**: Confirm HTTP API vs. REST API choice for API Gateway VPC Link to private ALB in CDK (REST API provides native AWS WAF + resource policies; HTTP API reduces per-request cost).
4. **Malware Scanning Strategy**: Confirm whether AWS GuardDuty Malware Protection for S3 or a containerized ClamAV Fargate/Lambda scanner fits the security budget for Stage 8.
