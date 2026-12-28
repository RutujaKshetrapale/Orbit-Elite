# ADR-001: Independent .NET 10 LTS Microservices Architecture

**Status:** Accepted (Revised 2026-12-28)  
**Owners:** Principal Cloud Architect / Senior .NET Architect  

---

## Context
ORBIT is an enterprise evidence intelligence platform with distinct domain boundaries: supplier lifecycle, document ingestion/S3 control, evidence extraction/graph relationships, investigation orchestration, deterministic compliance policies, recommendation packets, human approvals, and immutable auditing. Earlier Stage 0 drafts explored a Python FastAPI modular monolith on AWS Lambda, which mixed AI agent execution with core business governance in one runtime.

## Decision
Adopt **8 independent C# / ASP.NET Core Web API microservices on .NET 10 LTS** (`Supplier`, `Document`, `Evidence`, `Investigation`, `Policy`, `Recommendation`, `Approval`, `Audit`) plus **1 isolated Python AI Agent Service** (`Agent Service`):
1. Each `.NET` service is independently deployable, follows Clean Architecture internally (`Api`, `Application`, `Domain`, `Infrastructure`), uses `FluentValidation` and `xUnit`, and exposes REST (`/api/v1/*`) + internal gRPC contracts.
2. Runtime is pinned strictly to **.NET 10 LTS** (released Nov 11, 2025; End of Support Nov 14, 2028) using latest security patches. Automatic upgrades to future `.NET` STS releases are prohibited without a formal ADR.
3. All authoritative business rules, policy enforcement, supplier records, and approvals remain exclusively inside `.NET` microservices—never inside the Python AI layer.

## Alternatives Considered
1. **Python FastAPI Modular Monolith on AWS Lambda**:
   - *Superseded*: Stronger separation of duties, compile-time type safety, first-class gRPC/HTTP2 performance, and clear microservice ownership favor `.NET 10 LTS` independent services while isolating Python strictly to Strands AI agents.
2. **20+ Fine-Grained Nano-Services**:
   - *Rejected*: Splitting `ExtractedField` vs `EvidenceEdge` or `Supplier` vs `OnboardingCase` into separate services would create excessive chatty gRPC/distributed transaction overhead.

## Consequences
- **Positive**: Crisp domain isolation, independent scaling/deployment per service, deterministic C# policy enforcement, and clear enterprise security boundaries between business logic and AI agents.
- **Negative**: Requires disciplined gRPC contract versioning (`Orbit.BuildingBlocks`), distributed tracing (`X-Correlation-ID`), and careful cost management for 8 Fargate services.
