# Infrastructure & Deployment Strategy — ORBIT

**IaC Tool:** AWS CDK (TypeScript) under `infra/cdk/`  
**Target Region:** `ap-south-1` (Asia Pacific — Mumbai)  
**Compute:** Amazon ECS with AWS Fargate (8 `.NET 10` services) + Amazon Bedrock AgentCore Runtime (Python Strands)  

---

## 1. Local-First Development (Stages 1–6 — Zero Cloud Cost)

All services and the React frontend run locally before any AWS provisioning:
- **`.NET 10` Microservices**: Run via `dotnet run` or `docker-compose.yml` (`ASPNETCORE_ENVIRONMENT=Local`) backed by **DynamoDB Local** (`http://localhost:8001`), plus local S3/SQS-EventBridge mock adapters in later stages. On Windows environments where the `docker compose` CLI plugin is unavailable, use the standalone `docker-compose` (`docker-compose.exe`) command.
- **Python Strands Agent Service *(Stage 3+)* **: Runs locally via `uvicorn` / Strands CLI using `MockBedrockModel` and local MCP tool servers (zero Bedrock spend).
- **React + Vite Frontend**: Runs locally on `http://localhost:5173` (`npm run dev`) or `http://localhost:3000` (Docker Compose).

---

## 2. Independent Deployment Topology in `ap-south-1`

Each microservice has its own Dockerfile, ECR repository, ECS Fargate Service/Task Definition, Task IAM Role, and DynamoDB table managed via modular AWS CDK constructs:

```text
infra/cdk/
  bin/orbit.ts                      # App entrypoint pinning region: 'ap-south-1'
  lib/
    network-stack.ts                # VPC (2 AZs in ap-south-1), Private Subnets, VPC Endpoints, Private ALB, Cloud Map
    security-stack.ts               # KMS CMK, Cognito User Pool, Secrets Manager placeholders, CloudTrail
    data-stack.ts                   # 8 independent DynamoDB tables + S3 Document/Artifact bucket
    messaging-stack.ts              # EventBridge bus, SQS queues + DLQs
    services/                       # Per-service ECS Fargate constructs (independent deploy/scale)
    agentcore-stack.ts              # AgentCore Runtime, Gateway, Identity, Cedar Policy definitions
    workflow-stack.ts               # AWS Step Functions state machines
    edge-stack.ts                   # API Gateway (VPC Link -> Private ALB), CloudFront + S3 SPA
```

### Environments
- **`dev`**: Optional low-cost AWS sandbox; Fargate services scale to `desiredCount = 0` when idle.
- **`staging`**: Mirrors production topology in `ap-south-1` with PITR and automated smoke/load tests.
- **`prod`**: Multi-AZ ECS Fargate tasks, DynamoDB PITR, GuardDuty S3 Malware Protection, S3 Object Lock audit archive, manual GitHub Environment approval gate.

---

## 3. Pre-Deployment Verification Checklist (`ap-south-1`)

**Do NOT deploy cloud resources until Stage 8 AND the following regional checks are verified in the live AWS account:**
1. Confirm **Amazon Bedrock** model access enabled in `ap-south-1` for selected **Amazon Nova** (`amazon.nova-pro-v1:0` / `lite`) and/or **Anthropic Claude** cross-region inference profiles (India `ap-south-1`/`ap-south-2` or global profile) and verify TPM/RPM quotas.
2. Confirm **Amazon Bedrock AgentCore** (Runtime microVMs V2, Gateway, Identity, Cedar Policy, Observability) quotas and service-linked roles in `ap-south-1`.
3. Confirm `.NET 10` official Microsoft chiseled/runtime container base images (`mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled`) and latest security patch digests.
4. Configure **AWS Budgets** alerts before provisioning Bedrock or Fargate workloads.
5. Run `cdk bootstrap aws://<ACCOUNT_ID>/ap-south-1` and `cdk diff` review before `cdk deploy`.

---

## 4. CI/CD Pipelines (GitHub Actions)

- **`ci.yml` (Every PR)**:
  - Builds & tests all 8 `.NET 10` services (`dotnet test`, `dotnet format --verify-no-changes`), Python Strands (`ruff`, `mypy`, `pytest`), React (`tsc`, `vitest`, `vite build`), and `cdk synth` + `cdk-nag`.
- **`deploy-service.yml` (Per-Service Independent Release)**:
  - Path-filtered triggers (`services/<ServiceName>/**`, `agents/orbit-agent-service/**`, `frontend/**`, `infra/cdk/**`) build & scan container images via Trivy/ECR, push to ECR, and perform rolling ECS Fargate / AgentCore deployments via **GitHub OIDC Federation**—with automatic ECS circuit-breaker rollback on failed health checks.
