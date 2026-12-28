# Coding Standards — ORBIT

---

## 1. C# / ASP.NET Core Microservice Standards (.NET 10 LTS)

- **Runtime Pinning**: Target `net10.0` (**LTS**, supported Nov 11, 2025 – Nov 14, 2028) with latest security patches. Never auto-upgrade to a `.NET` STS release without an explicit ADR.
- **Compiler & Static Analysis**:
  - Enable `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, and `<ImplicitUsings>enable</ImplicitUsings>` in `Directory.Build.props`.
  - Enforce `.editorconfig` and `dotnet format --verify-no-changes` in CI.
- **Clean Service Architecture**:
  - `<Service>.Domain` has zero dependencies on ASP.NET Core, AWS SDK, or gRPC packages.
  - External REST contracts use `FluentValidation` and `Microsoft.AspNetCore.OpenApi`.
  - Internal gRPC contracts live in versioned `.proto` files (`orbit/v1/*.proto`) inside `Orbit.BuildingBlocks` with explicit deadlines and `CancellationToken` propagation on every RPC call.
- **Resilience & Error Handling**:
  - Use `Microsoft.Extensions.Http.Resilience` / Polly v8 for gRPC/HTTP client timeouts, bounded retries, and circuit breakers.
  - Map domain exceptions (`OrbitAuthorizationException`, `PolicyBlockedException`, `ConcurrencyConflictException`) centrally via `IExceptionHandler` to the standardized `ErrorResponse` JSON envelope.
- **Structured Logging**:
  - Emit single-line JSON logs via Serilog / `Microsoft.Extensions.Logging` enriched with `CorrelationId`, `CaseId`, `ActorId`, and `ServiceName`.
  - Redact sensitive properties (`tax_id`, `iban`, `authorization`, `raw_document_text`).

---

## 2. Python AI Agent Service Standards (Python 3.12+ / AWS Strands)

- **Scope Rule**: Python code is strictly limited to `agents/orbit-agent-service/` (Strands agents, MCP client adapters, prompt isolation, AgentCore Runtime entrypoint). No business state persistence or policy rule engines in Python.
- **Typing & Formatting**: Strict typing (`mypy --strict`), `ruff` formatting/linting, and Pydantic v2 structured output models passed to Strands agents.
- **Prompt Isolation**: Always wrap untrusted document excerpts in `<untrusted_document_content>` delimiters; never interpolate raw document strings into system instructions.

---

## 3. TypeScript Frontend & AWS CDK Standards

- **Frontend (React + TypeScript + Vite + Tailwind + shadcn/ui + React Flow + Recharts)**:
  - `"strict": true`, `"noUncheckedIndexedAccess": true`, zero `any`.
  - Generate TypeScript API DTOs from `docs/api/openapi.yaml` (`openapi-typescript`).
  - `eslint` + `prettier` enforced in CI; keep all authoritative policy/RBAC rules in `.NET` backends.
- **Infrastructure as Code (`infra/cdk/`, TypeScript)**:
  - Strict TypeScript, parameterized environment configs (`dev`, `staging`, `prod`), zero hardcoded AWS account IDs or secrets, `cdk-nag` security checks enabled.

---

## 4. Git & Pull Request Discipline
- Conventional Commits (`feat(policy-service): ...`, `fix(agent-service): ...`, `docs(adr): ...`).
- Every PR must pass `dotnet test`, `pytest`, frontend `tsc`/`vitest`, and `cdk synth` checks.
