# Cost Management & FinOps Strategy — ORBIT

ORBIT is engineered as a **cost-conscious enterprise portfolio architecture**. Running 8 ECS Fargate microservices plus VPC networking, Bedrock, and AgentCore carries real baseline infrastructure costs if left running 24/7—so cost controls are explicit by environment.

> **Important FinOps Warning**: **AWS Budgets alerts are notification triggers only—they are NOT hard spending caps.** When a budget threshold is crossed, AWS sends an SNS/Email alert (or optionally triggers a custom automation), but AWS services continue running and incurring charges unless automated shutdown/throttling actions or manual intervention occur.

---

## 1. Local Development Phase (Stages 1–7): \$0.00 AWS Spend
- Entire platform (8 `.NET` services, DynamoDB Local, local S3 emulator, Strands `MockBedrockModel`, React Vite UI) runs inside Docker Compose locally with zero AWS account or billing.

---

## 2. Expected AWS Cost Categories (`ap-south-1` — When Deployed)

| Category | Cost Driver | Portfolio Cost Optimization Strategy |
|---|---|---|
| **Amazon ECS Fargate (8 .NET services)** | vCPU-hours & GB-hours (`0.25 vCPU / 0.5 GB` per service) | **Biggest fixed cost if left running 24/7.** In `dev`, scale all ECS services to `desiredCount = 0` outside active demo/test sessions via scheduled CDK/EventBridge Lambda or CLI script. Use Fargate Spot where non-critical. |
| **VPC Networking (NAT Gateway / ALB / VPC Endpoints)** | NAT Gateway (~\$32/mo + data) + ALB hourly fee (~\$16–20/mo) | Use **1 shared Private ALB** with host/path routing (not 8 ALBs). Prefer Gateway VPC Endpoints for **S3 & DynamoDB (free)**; evaluate whether a single NAT Gateway or Interface Endpoints are cheaper for `dev` shutdown windows, and tear down or stop `dev` NAT/ALB stacks when inactive for weeks. |
| **Amazon Bedrock & AgentCore** | Input/output LLM tokens + AgentCore Runtime microVM session duration | Use `MockBedrockModel` in CI/dev; cache doc extractions by `(doc_id, sha256)`; route classification/extraction to **Amazon Nova Lite/Pro** where appropriate; enforce `MAX_RUN_TOKENS = 80,000` and `max_turns = 5`. |
| **Amazon DynamoDB** | On-Demand RRU/WRU across 8 tables | `PAY_PER_REQUEST` costs **\$0 when idle** (unlike provisioned capacity across 8 tables). Enable TTL on `IDEMP#` items; avoid DynamoDB Scans. |
| **Amazon S3** | GB stored + KMS requests | Lifecycle policy: transition superseded/archived docs to Standard-IA (90d) and Glacier Instant Retrieval (365d); abort incomplete multipart uploads (1d); enable **S3 Bucket Keys** to reduce KMS request fees. |
| **AWS KMS** | ~\$1/mo per CMK | Share **one** `orbit-{env}-data-cmk` across S3, DynamoDB, and SQS per environment rather than 10 separate CMKs. |
| **CloudWatch Logs & Observability** | Log ingestion/storage GB + OTel spans | Enforce **7–14 day retention** in `dev`/`staging` and 90 days in `prod`; never log raw PDF text or verbose HTTP bodies. |

---

## 3. Mandatory Cost Guardrails Before Stage 8 Deployment

1. **Pre-Deployment Cost Estimation**: Run `AWS Pricing Calculator` / Infracost against `cdk synth` output for `dev` and `staging` before `cdk deploy`.
2. **AWS Budgets & Billing Alarms**: Configure monthly AWS Budgets at **\$10, \$25, and \$50** with SNS notifications + Billing Alarm in CloudWatch. Remember: **budgets alert only—they do not stop billing.**
3. **Automated Dev Environment Shutdown**: Include an EventBridge Scheduler rule (e.g., 21:00 IST nightly) scaling `dev` ECS Fargate services to `desiredCount = 0` so forgotten demo environments do not burn compute overnight.
4. **Bedrock & Agent Execution Hard Limits**:
   - `Investigation Service` tracks `estimated_cost_usd` per `InvestigationRun` and rejects new runs if case daily retry quota is exceeded.
   - Step Functions concurrency cap + Strands `max_turns = 5` + `120s` session timeout prevent runaway token loops.
