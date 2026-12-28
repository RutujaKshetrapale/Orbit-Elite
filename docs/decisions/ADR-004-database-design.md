# ADR-004: Independent Per-Service DynamoDB Ownership Strategy

**Status:** Accepted (Revised 2026-12-28)  
**Owners:** Senior .NET Architect / AWS Solutions Architect  

---

## Context
Earlier Stage 0 drafts proposed a shared `orbit-core` DynamoDB table storing entities from all domain areas. However, finalized microservice boundaries require independent deployment, strict data encapsulation, and least-privilege IAM scoping per `.NET 10` service.

## Decision
1. **Amazon DynamoDB** is the primary database across all 8 stateful `.NET 10` microservices (`On-Demand` capacity, SSE-KMS, PITR in Staging/Prod).
2. **Strict Per-Service Table Ownership**: Each `.NET` service owns its dedicated DynamoDB table (`orbit-{env}-suppliers`, `documents`, `evidence`, `investigations`, `policies`, `recommendations`, `approvals`, `audit-events`), PK/SK schema, GSIs, conditional writes, and optimistic concurrency (`version`).
3. **No Shared Database Access**: No `.NET` service—and certainly not the Python `Agent Service`—may query or mutate another service's DynamoDB table directly. Cross-service reads/writes occur strictly via gRPC, EventBridge/SQS, or MCP Gateway adapters.
4. **S3 Binary Separation**: Raw vendor PDFs/images and sanitized extraction artifacts reside in **Amazon S3** owned by `Document Service`; DynamoDB stores metadata, checksums, and S3 references only.

## Alternatives Considered
1. **Single Shared `orbit-core` DynamoDB Table Across All Services**:
   - *Superseded*: Tightly couples 8 independent microservices to shared PK/SK schemas and prevents strict per-service IAM table isolation.
2. **Adding Amazon Neptune (Graph DB) or RDS PostgreSQL**:
   - *Rejected*: Unjustified operational and idle-cost overhead for MVP; case-scoped evidence graphs (`PK = CASE#<id>`) fit cleanly in a single DynamoDB partition query inside `orbit-{env}-evidence`.

## Consequences
- **Positive**: True microservice independence, zero idle DB capacity cost (`PAY_PER_REQUEST`), crystal-clear IAM least privilege, and strong tamper isolation on `orbit-{env}-audit-events`.
- **Negative**: Cross-service views (like `CaseDossier`) require bounded parallel gRPC fan-out (`Investigation Service` BFF) rather than a single cross-domain DB query.
