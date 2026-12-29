# ORBIT — Enterprise Evidence Intelligence & Agentic Decision Platform

> **Tagline:** Turning Enterprise Evidence Into Intelligent, Explainable Decisions.

ORBIT is an enterprise evidence intelligence platform that investigates, verifies, connects, and evaluates business documents using specialized AI agents, deterministic policy engines, and governed human approval workflows.

The initial business domain is **enterprise supplier onboarding, supplier evidence verification, compliance investigation, and explainable decision support**.

---

## Current Project Stage

**Stage 1 — Local Development Foundation & Core .NET 10 Vertical Slice**

### Implemented in Stage 1
- **`services/Orbit.BuildingBlocks/`**: Shared cross-cutting contracts ONLY (`orbit/v1/audit.proto` gRPC contract, `X-Correlation-ID` HTTP & gRPC propagation, structured Serilog JSON logging, OpenTelemetry instrumentation, standardized `ErrorResponse` handler, DynamoDB Local client/health check, `/health/live`, `/health/ready`, and `/api/v1/health` endpoints).
- **`services/AuditService/`**: Independent `.NET 10 LTS` microservice (`Domain`, `Application`, `Infrastructure`, `Api`, `UnitTests`, `IntegrationTests`) owning `orbit-local-audit-events` in DynamoDB Local with append-only writes (`PutItem` + `Query` only), gRPC `AuditGrpc.RecordAuditEvent`, and REST query/ingestion endpoints.
- **`services/SupplierService/`**: Independent `.NET 10 LTS` microservice (`Domain`, `Application`, `Infrastructure`, `Api`, `UnitTests`, `IntegrationTests`) owning `orbit-local-suppliers` in DynamoDB Local with `FluentValidation`, `Idempotency-Key` transactional persistence, synchronous gRPC audit recording to `AuditService`, and durable `OUTBOX#AUDIT` background retry on partial failure.
- **`frontend/`**: React 19 + TypeScript (strict) + Vite + Tailwind CSS v4 + shadcn/ui-style primitives + React Router + TanStack Query SPA with a working Suppliers vertical slice (create supplier -> persist -> audit -> list -> inspect detail & audit trail) and placeholders for Stages 2–6.
- **`docker-compose.yml` & `.github/workflows/ci.yml`**: Local orchestration for `dynamodb-local`, `audit-service`, `supplier-service`, and `frontend` with zero AWS credentials required, plus CI checks for `.NET 10` and `frontend`.

### Deferred to Later Stages (Not Yet Implemented)
- **Stage 2**: `DocumentService` and presigned upload / magic-byte validation.
- **Stage 3–5**: `EvidenceService`, `agents/orbit-agent-service/` (Python 3.12 + `uv` + AWS Strands SDK + `MockBedrockModel`), `InvestigationService`, and React Flow Evidence Relationship Graph.
- **Stage 6**: `PolicyService`, `RecommendationService`, `ApprovalService`, and Amazon Cognito JWT authentication / RBAC / Segregation of Duties.
- **Stage 7–10**: `infra/cdk/` (AWS CDK TypeScript targeting `ap-south-1`), Amazon Bedrock AgentCore live deployment, and load testing.

---

## Repository Structure (Stage 1)

```text
ORBIT/
  Orbit.sln
  Directory.Build.props            # net10.0, Nullable, TreatWarningsAsErrors
  Directory.Packages.props         # Central NuGet package version management
  .editorconfig
  .gitignore
  .env.example
  docker-compose.yml
  .github/
    workflows/
      ci.yml
  services/
    Orbit.BuildingBlocks/
      src/Orbit.BuildingBlocks/
    SupplierService/
      Dockerfile
      src/SupplierService.{Domain,Application,Infrastructure,Api}/
      tests/SupplierService.{UnitTests,IntegrationTests}/
    AuditService/
      Dockerfile
      src/AuditService.{Domain,Application,Infrastructure,Api}/
      tests/AuditService.{UnitTests,IntegrationTests}/
  frontend/
    Dockerfile
    nginx.conf
    src/
  docs/
```

---

## Prerequisites & Environment Requirements

- **.NET 10 LTS SDK** (`10.0.x`) — required to build and test `Orbit.sln` locally.
- **Node.js 24 LTS** + `npm` — required for `frontend/`.
- **Docker Desktop** + **Docker Compose** (`docker compose` or standalone `docker-compose.exe`).
- **No AWS account or AWS credentials** are required for Stage 1. DynamoDB Local uses placeholder local credentials (`orbit-local`).
- *(Future Stage 3)*: Python 3.12+ and `uv` will be used when `agents/orbit-agent-service/` is introduced.

---

## Environment Variables

Copy `.env.example` if overriding defaults locally:

| Variable | Service | Default (Local) | Purpose |
|---|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `.NET Services` | `Local` | Enables local OpenAPI & local appsettings |
| `DynamoDb__ServiceUrl` | `.NET Services` | `http://localhost:8001` (Compose: `http://dynamodb-local:8000`) | DynamoDB Local endpoint |
| `DynamoDb__Region` | `.NET Services` | `ap-south-1` | Target AWS region identifier |
| `DynamoDb__TableName` | `SupplierService` / `AuditService` | `orbit-local-suppliers` / `orbit-local-audit-events` | Service-owned table name |
| `DynamoDb__AutoCreateTable` | `.NET Services` | `true` | Bootstraps local tables on startup |
| `AuditService__GrpcEndpoint` | `SupplierService` | `http://localhost:5102` (Compose: `http://audit-service:5102`) | Internal gRPC target for `AuditService` |
| `AuditService__DeadlineSeconds` | `SupplierService` | `3` | Explicit gRPC deadline per call |
| `VITE_SUPPLIER_API_URL` | `frontend` | `""` (uses Vite/Nginx proxy) | Optional override for `SupplierService` URL |
| `VITE_AUDIT_API_URL` | `frontend` | `""` (uses Vite/Nginx proxy) | Optional override for `AuditService` URL |

---

## Local Development Setup

### Option A: Run Entire Stack via Docker Compose

Ensure Docker Desktop is running, then run from the repository root:

```powershell
# If the `docker compose` CLI plugin is unavailable on Windows, use `docker-compose`:
docker-compose up --build
```

Exposed local endpoints:
- **Frontend SPA**: `http://localhost:3000`
- **SupplierService REST**: `http://localhost:5001` (`http://localhost:5001/health/live`, `/health/ready`, `/api/v1/health`)
- **SupplierService gRPC**: `http://localhost:5101`
- **AuditService REST**: `http://localhost:5002` (`http://localhost:5002/health/live`, `/health/ready`, `/api/v1/health`)
- **AuditService gRPC**: `http://localhost:5102`
- **DynamoDB Local**: `http://localhost:8001`

### Option B: Run Services Natively (for Fast Iteration)

1. Start DynamoDB Local only:
   ```powershell
   docker-compose up -d dynamodb-local
   ```
2. Start `AuditService`:
   ```powershell
   dotnet run --project services/AuditService/src/AuditService.Api/AuditService.Api.csproj
   ```
3. Start `SupplierService`:
   ```powershell
   dotnet run --project services/SupplierService/src/SupplierService.Api/SupplierService.Api.csproj
   ```
4. Start the React frontend:
   ```powershell
   cd frontend
   npm install
   npm run dev
   ```
   Open `http://localhost:5173`.

---

## Audit Reliability & Partial Failure Handling

`SupplierService` and `AuditService` own separate DynamoDB tables (`orbit-local-suppliers` and `orbit-local-audit-events`). Cross-service calls are **not** wrapped in distributed 2PC transactions:

1. `SupplierService` validates the request (`FluentValidation`) and persists the `Supplier` (plus optional `Idempotency-Key`) to `orbit-local-suppliers` first. **If DynamoDB persistence fails, `POST /api/v1/suppliers` fails (`503`/`500`) and never reports success or records an audit event.**
2. After supplier persistence succeeds, `SupplierService` calls `AuditService` synchronously via gRPC (`AuditGrpc.RecordAuditEvent`) with a `3s` deadline and Polly bounded retries (`X-Correlation-ID` propagated in metadata).
3. If `AuditService` is unavailable or times out (partial failure), `SupplierService` writes a durable `OUTBOX#AUDIT` item into `orbit-local-suppliers`, returns `X-Audit-Status: PENDING_RETRY`, and `AuditOutboxRelayService` retries delivery asynchronously until `AuditService` idempotently persists the event (keyed by `event_id` + `timestamp_utc`).

---

## Testing Instructions

### .NET Solution (Requires .NET 10 SDK)

Run unit, API host, and in-process gRPC transport tests (no Docker/DynamoDB Local required):
```powershell
dotnet restore Orbit.sln
dotnet format Orbit.sln --verify-no-changes --no-restore
dotnet build Orbit.sln --configuration Release --no-restore
dotnet test Orbit.sln --configuration Release --no-build --filter "Category!=DynamoDbLocal"
```

Run DynamoDB Local & Outbox integration tests (requires Docker running `dynamodb-local` on port `8001`, zero AWS credentials required):
```powershell
docker-compose up -d dynamodb-local
$env:ORBIT_DYNAMODB_URL = "http://localhost:8001"
dotnet test Orbit.sln --configuration Release --no-build --filter "Category=DynamoDbLocal"
```

Run only real gRPC transport integration tests:
```powershell
dotnet test Orbit.sln --configuration Release --no-build --filter "Category=Grpc"
```

### Frontend
```powershell
cd frontend
npm install
npm run typecheck
npm test
npm run build
```

---

## Troubleshooting

- **`NETSDK1045: The current .NET SDK does not support targeting .NET 10.0`**: Install the **.NET 10 LTS SDK (`10.0.x`)**. Do not downgrade `Directory.Build.props` to `.NET 9`.
- **`docker: unknown command: docker compose`**: On Windows setups where the `docker compose` plugin is not registered, invoke `docker-compose` (`docker-compose.exe`) directly.
- **`open //./pipe/docker_engine: The system cannot find the file specified`**: Start **Docker Desktop** before running `docker-compose up`.
- **Readiness (`/health/ready`) returns `503 not_ready`**: Confirm `dynamodb-local` is running on port `8001` (native) or `dynamodb-local:8000` (Compose) and tables (`orbit-local-suppliers`, `orbit-local-audit-events`) were bootstrapped.

---

## Documentation Map

- [Product Requirements Document (PRD)](./docs/product/product-requirements-document.md) | [Business Workflows](./docs/product/business-workflows.md) | [User Personas](./docs/product/user-personas.md)
- [Finalized Technology Stack](./docs/architecture/technology-stack.md) | [System Architecture](./docs/architecture/system-architecture.md) | [Component Architecture](./docs/architecture/component-architecture.md) | [Database Design](./docs/architecture/database-design.md)
- [API Design Guide](./docs/api/api-design.md) | [OpenAPI 3.1 Specification](./docs/api/openapi.yaml)
- [Coding Standards](./docs/engineering/coding-standards.md) | [Testing Strategy](./docs/engineering/testing-strategy.md) | [Deployment Strategy](./docs/engineering/deployment-strategy.md)
- [Implementation Roadmap (Stages 0–10)](./docs/roadmap/implementation-roadmap.md) | [Stage Acceptance Criteria](./docs/roadmap/stage-acceptance-criteria.md)
