# ADR-005: Multi-Pattern Service Communication (REST, gRPC, Event-Driven)

**Status:** Accepted (2026-12-28)  
**Owners:** Principal Cloud Architect / Senior .NET Architect  

---

## Context
With 8 independent `.NET 10` microservices, 1 Python Strands `Agent Service`, and an SPA frontend, ORBIT needs explicit communication rules to avoid brittle synchronous call chains, chatty external APIs, or lost domain events.

## Decision
Standardize on **three distinct communication patterns**:
1. **External Client -> Backend (HTTPS REST)**:
   - React + Vite SPA communicates via **Amazon API Gateway** (Cognito JWT Authorizer) -> VPC Link -> Private ALB -> `.NET` REST APIs (`/api/v1/*`).
   - `Investigation Service` acts as Case Dossier read BFF so the SPA does not orchestrate 8 client-side calls per case view.
2. **Internal Synchronous Service-to-Service (gRPC over HTTP/2)**:
   - `.NET` services communicate internally using strongly typed Protobuf contracts (`Grpc.AspNetCore`) via **ECS Service Connect (Cloud Map)** with explicit `1.5s–3.0s` deadlines, `CancellationToken`, internal auth, Polly v8 bounded retries (reads only), and circuit breakers.
   - Deep synchronous call chains (> 2 hops) are prohibited.
3. **Asynchronous Event-Driven (Amazon EventBridge + Amazon SQS)**:
   - S3 upload triggers, domain notifications, and non-blocking audit/projection updates flow via schema-versioned (`event_version: "1.0"`) EventBridge events into service-owned SQS queues with DLQs (`maxReceiveCount = 3`) and idempotent consumers.

## Alternatives Considered
1. **REST JSON Everywhere Internally**:
   - *Rejected*: Lacks strict Protobuf contract generation and HTTP/2 multiplexing benefits between `.NET 10` services.
2. **Kafka / MSK Event Backbone**:
   - *Rejected*: Always-on cluster cost and operational complexity unwarranted when EventBridge + SQS satisfy ORBIT's serverless throughput.

## Consequences
- **Positive**: Fast strongly typed internal validation (e.g., `Approval -> Policy`), resilient decoupled background ingestion/auditing, and clean OpenAPI + Protobuf governance.
- **Negative**: Requires maintaining `.proto` contracts in `Orbit.BuildingBlocks` and monitoring SQS DLQs.
