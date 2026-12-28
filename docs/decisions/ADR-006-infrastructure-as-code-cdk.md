# ADR-006: Compute & Infrastructure as Code (ECS Fargate & AWS CDK TypeScript)

**Status:** Accepted (2026-12-28)  
**Owners:** AWS Solutions Architect / Principal Cloud Architect  

---

## Context
ORBIT requires independent deployment and scaling for 8 `.NET 10 LTS` microservices, private VPC service-to-service gRPC communication, Step Functions orchestration, and Bedrock AgentCore integration in `ap-south-1` (Mumbai).

## Decision
1. **Compute**: Deploy the 8 `.NET 10` microservices on **Amazon ECS with AWS Fargate** (serverless containers, zero EC2 host patching) using a single shared Private ALB + ECS Service Connect. Deploy the Python Strands `Agent Service` on **Amazon Bedrock AgentCore Runtime**.
2. **Infrastructure as Code**: Use **AWS CDK with TypeScript** (`infra/cdk/`) as the single IaC tool, pinning `ap-south-1` and enabling `cdk-nag` compliance checks.
3. **Non-Additions**: Explicitly exclude Kubernetes/EKS and external service meshes (Istio) to keep operational complexity appropriate for the team.

## Alternatives Considered
1. **AWS Lambda + AWS SAM for All .NET Services**:
   - *Superseded*: Native persistent HTTP/2 gRPC servers (`Grpc.AspNetCore`), long-lived connection pooling, and uniform Docker container workflows fit ECS Fargate cleanly without Lambda gRPC/cold-start workarounds.
2. **Amazon EKS (Kubernetes)**:
   - *Rejected*: High control-plane cost, cluster upgrade burden, and operational overhead unnecessary for 8 services on AWS.
3. **Terraform**:
   - *Deferred*: AWS CDK TypeScript provides higher-level L2/L3 constructs for ECS Service Connect, Step Functions, and API Gateway VPC Links and aligns with TypeScript frontend tooling.

## Consequences
- **Positive**: Each `.NET` service scales and deploys independently via Docker + ECR; strong type-safe IaC in TypeScript.
- **Negative**: ECS Fargate + VPC NAT/ALB incur baseline hourly costs when active; mitigated by local-first Docker Compose development (Stages 1–7) and scaling `dev` Fargate tasks to `0` when idle.
