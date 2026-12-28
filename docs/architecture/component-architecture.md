# Component Architecture — ORBIT

This document defines the internal architecture of the **8 .NET 10 LTS microservices**, the **Python Strands Agent Service**, the **React/TypeScript frontend**, and the **AWS CDK infrastructure workspace**.

---

## 1. Repository & Workspace Layout (Target Stage 1+ Structure)

```text
ORBIT/
  services/
    Orbit.BuildingBlocks/        # Shared cross-cutting contracts ONLY (Protobuf definitions, CorrelationId, Logging, ErrorEnvelope, Resilience)
    SupplierService/             # .NET 10 ASP.NET Core Web API + gRPC + xUnit
    DocumentService/             # .NET 10 ASP.NET Core Web API + gRPC + SQS BackgroundService + S3 adapter
    EvidenceService/             # .NET 10 ASP.NET Core Web API + gRPC + deterministic normalizers
    InvestigationService/        # .NET 10 ASP.NET Core Web API + gRPC + Step Functions client + Dossier BFF
    PolicyService/               # .NET 10 ASP.NET Core Web API + gRPC + Deterministic Policy Engine
    RecommendationService/       # .NET 10 ASP.NET Core Web API + gRPC + Policy Outcome Guard
    ApprovalService/             # .NET 10 ASP.NET Core Web API + gRPC + SoD & RBAC Guards
    AuditService/                # .NET 10 ASP.NET Core Web API + gRPC + SQS Audit Consumer
  agents/
    orbit-agent-service/         # Python 3.12+ AWS Strands Agents SDK + MCP client + AgentCore Runtime entrypoint + pytest
  frontend/                      # React + TypeScript + Vite + Tailwind + shadcn/ui + React Flow + Recharts
  infra/
    cdk/                         # AWS CDK (TypeScript) stacks targeting ap-south-1
  docker-compose.yml             # Local dev stack (services, DynamoDB Local, LocalStack/mock S3)
```

> **Strict Rule**: `Orbit.BuildingBlocks` contains zero domain entities or database access code. Services never share a `.NET` data-access project or DynamoDB table.

---

## 2. Internal Architecture of Each .NET 10 LTS Microservice

Every `.NET 10` microservice follows Clean Architecture internally:

```text
<ServiceName>/
  src/
    <Service>.Api/               # REST Controllers/Minimal APIs, gRPC Services, FluentValidation, Auth/RBAC middleware, HealthChecks
    <Service>.Application/       # Command/Query handlers, Use Cases, Port interfaces (IRepository, IEventPublisher)
    <Service>.Domain/            # Entities, Value Objects, Domain Invariants, State Machine rules (zero AWS/ASP.NET deps)
    <Service>.Infrastructure/    # DynamoDB repository, S3/SQS/EventBridge/gRPC clients + Local Mock adapters
  tests/
    <Service>.UnitTests/         # xUnit domain, validation, and policy logic tests
    <Service>.IntegrationTests/  # WebApplicationFactory + DynamoDB Local / gRPC contract tests
```

### Standard Cross-Cutting Capabilities per .NET Service
- **Validation**: `FluentValidation` registered on all REST DTOs and gRPC command inputs.
- **OpenAPI**: First-party `Microsoft.AspNetCore.OpenApi` per service, aggregated into the unified API Gateway spec.
- **Health Checks**: `GET /health/live` (liveness), `GET /health/ready` (readiness verifying DynamoDB/dependency reachability), plus `Grpc.AspNetCore.HealthChecks` for internal gRPC probes.
- **Resilience**: `Microsoft.Extensions.Http.Resilience` / Polly v8 providing explicit timeouts (`1.5s–3s`), bounded retries (jittered exponential backoff on transient failures only), and circuit breakers on gRPC clients.

---

## 3. Component Diagram (Frontend, Microservices & AgentCore)

```mermaid
flowchart TB
    subgraph FE["Frontend SPA (React + TypeScript + Vite)"]
        UI_Case[Case Workspace & Queue\nTailwind + shadcn/ui]
        UI_Graph[Evidence Graph Viewer\nReact Flow]
        UI_Dash[Compliance & Cost Dashboards\nRecharts]
        UI_Doc[Document Upload & Inspector]
    end

    subgraph Edge["API Gateway + Private ALB"]
        GW_Auth[Cognito JWT Authorizer]
        ALB_Route[Path Router /api/v1/*]
    end

    subgraph DotNet["8 Independent .NET 10 Services (ECS Fargate)"]
        S_SUP[Supplier Service]
        S_DOC[Document Service]
        S_EVD[Evidence Service]
        S_INV[Investigation Service]
        S_POL[Policy Service]
        S_REC[Recommendation Service]
        S_APR[Approval Service]
        S_AUD[Audit Service]
    end

    subgraph AI["AI Layer (Bedrock AgentCore)"]
        AC_RT[AgentCore Runtime\nPython + Strands SDK]
        AC_GW[AgentCore Gateway\nMCP + Cedar Policy + Identity]
    end

    FE -->|REST + JWT| Edge --> DotNet
    S_INV -->|Step Functions| AC_RT
    AC_RT -->|MCP Tool Calls| AC_GW
    AC_GW -->|Authorized Service Endpoints| S_DOC
    AC_GW -->|Authorized Service Endpoints| S_EVD
    AC_GW -->|Authorized Service Endpoints| S_POL
    AC_GW -->|Authorized Service Endpoints| S_INV
```

---

## 4. Python Agent Service (`orbit-agent-service`) Components

- **Strands Agent Definitions (`agents/`)**: Six specialized agents (`DocumentIntelligence`, `EvidenceVerification`, `ComplianceInvestigation`, `PolicyAnalysis`, `InvestigationCoordinator`, `Recommendation`) configured with strict Pydantic/dataclass structured output schemas.
- **MCP Client Adapter (`mcp_client.py`)**: Connects exclusively to **AgentCore Gateway** using **AgentCore Identity** credentials; discovers only permitted MCP tools (`read_sanitized_document`, `get_case_extracted_fields`, `get_compliance_checklist`, `get_policy_definition`, etc.).
- **Prompt Isolation Wrapper (`isolation.py`)**: Wraps all document-derived text in `<untrusted_document_content>` boundaries before passing context to Bedrock models.
- **Local Development Parity (`local_runner.py`)**: Runs the same Strands agent definitions locally via FastAPI/CLI against `MockBedrockModel` or sandboxed MCP stubs at \$0 AWS spend.

---

## 5. Frontend Component Architecture (React + TypeScript + Vite)

- **UI Framework**: Tailwind CSS + **shadcn/ui** accessible primitives (Data Tables, Dialogs, Drawers, Badges, Tabs).
- **Evidence Relationship Graph (`React Flow`)**: Interactive node-and-edge graph visualizing Documents, Extracted Fields, and `CORROBORATES` / `CONTRADICTS` / `EXPIRED_FOR` / `SUPERSEDES` edges; clicking an edge opens the side-by-side discrepancy drawer with PDF page citations.
- **Operational & Governance Dashboards (`Recharts`)**: Case pipeline funnel, SLA aging, policy outcome distribution, and Bedrock token/cost utilization charts.
- **Strict Client-Side Invariants**: Frontend mirrors RBAC/policy state for UX clarity (disabling invalid Approve buttons), while `.NET` services enforce all authorization and policy gates authoritatively.
