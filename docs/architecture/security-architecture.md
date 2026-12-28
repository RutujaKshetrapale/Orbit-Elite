# Security Architecture — ORBIT

ORBIT implements **Zero Trust**, **Defense-in-Depth**, and **Least Privilege** across its `.NET 10 LTS` microservices, AWS serverless infrastructure (`ap-south-1`), and Python Strands / Amazon Bedrock AgentCore AI layer.

---

## 1. Identity, Authentication & Authorization

### 1.1 External User Authentication (Amazon Cognito)
- Human users authenticate via **Amazon Cognito User Pools** (OIDC Authorization Code + PKCE; MFA mandatory in Staging/Prod).
- API Gateway validates JWT signature, issuer, audience, and expiry before forwarding requests over VPC Link to the Private ALB.
- Every `.NET 10` microservice independently re-validates JWT claims and enforces endpoint RBAC (`PROCUREMENT_ANALYST`, `COMPLIANCE_REVIEWER`, `APPROVER`, `POLICY_ADMIN`, `AUDITOR`) and resource-level checks.

### 1.2 Service-to-Service Authentication (.NET <-> .NET gRPC)
- Internal gRPC calls operate strictly inside private VPC subnets via **ECS Service Connect (AWS Cloud Map)**.
- Each service runs under a dedicated ECS Task IAM Role and authenticates internal calls using signed short-lived internal service tokens / mutual TLS or IAM-scoped service identity headers + strict network security group rules allowing traffic only between authorized service pairs.

### 1.3 AI Agent Identity (AgentCore Identity & IAM)
- The Python Strands `Agent Service` runs in **AgentCore Runtime** with a dedicated, least-privilege IAM execution role.
- **AgentCore Identity** manages workload identity and scoped credentials for MCP calls through **AgentCore Gateway**; agents **never** act as authorization authorities and **never** receive user approval privileges.

### 1.4 Segregation of Duties (SoD)
- `Approval Service` verifies via gRPC against `Supplier Service` and `Document Service` that `actor.sub != case.created_by` and `actor.sub` did not upload the active evidence under review (enforced in Staging/Prod).

---

## 2. Data Protection, KMS & Secrets Management

| Layer | Security Control |
|---|---|
| **In Transit** | TLS 1.2+ on CloudFront/SPA, API Gateway, S3 (`aws:SecureTransport: true`), AgentCore Gateway, and internal HTTP/2 gRPC |
| **At Rest (DynamoDB)** | All 8 service-owned DynamoDB tables encrypted with AWS KMS customer-managed key (`orbit-{env}-data-cmk`) with annual key rotation |
| **At Rest (S3)** | SSE-KMS with S3 Bucket Keys enabled, Block Public Access (all 4 flags ON), S3 Versioning ON |
| **Secrets** | **AWS Secrets Manager** stores webhook/internal signing keys and future integration credentials; ECS task definitions inject secrets via `secrets` references—never plaintext env vars or Git |

---

## 3. Document Upload Security, Validation & Malware Scanning

1. **Private S3 + Presigned URLs**: Clients never send file binaries through API Gateway/ECS. `Document Service` issues 10-minute presigned `PUT` URLs locked to `Content-Type`, max `Content-Length <= 25 MB`, and `x-amz-server-side-encryption: aws:kms`.
2. **Validation Pipeline**:
   - `Document Service` SQS consumer inspects magic bytes (`%PDF-`, JPEG, PNG), validates PDF structural integrity (rejecting encrypted/password-locked or malformed files), computes SHA-256 checksums, and limits page count (<= 100 pages MVP).
   - **Malware Scanning Strategy**: Raw uploads land in a quarantine/raw S3 prefix (`raw/`). In Stage 8 (Staging/Prod), **Amazon GuardDuty Malware Protection for S3** (or a dedicated containerized ClamAV scanner if selected before deployment) scans objects before `Document Service` promotes sanitized page text/images to the `artifacts/` prefix.
3. **SSRF Protection**: `Document Service` and `Agent Service` accept **no** user-supplied URLs for fetching remote documents; all uploads come strictly from client -> presigned S3 key. Outbound internet egress from private Fargate subnets is blocked/minimized via security groups and VPC endpoints.

---

## 4. AI Agent Security & Prompt Injection Controls

1. **AgentCore Policy (Cedar)**: Enforces deterministic tool-level allowlists per agent role at **AgentCore Gateway** (e.g., blocking write tools or cross-case reads even if an LLM is manipulated).
2. **Untrusted Content Isolation**: Extracted document text is sanitized and wrapped in `<untrusted_document_content>` XML delimiters.
3. **Authority Isolation**: Agents cannot access DynamoDB directly, cannot modify `Policy Service` rules, and cannot call `Approval Service`. `.NET` `Recommendation Service` rejects any recommendation contradicting `Policy Service`.
4. **No Unrestricted Execution**: AgentCore Runtime microVMs have zero shell tools, zero unrestricted filesystem access, and zero arbitrary HTTP tools.

---

## 5. Network Segmentation, API Throttling & Auditability

- **Network Segmentation**:
  - Public Tier: CloudFront / API Gateway only.
  - Private Application Tier: Private ALB + ECS Fargate `.NET` services in private subnets (Security Groups allow ingress ONLY from ALB/Service Connect peers on explicit REST/gRPC ports).
  - AWS PrivateLink / VPC Endpoints for S3, DynamoDB, Bedrock Runtime, Secrets Manager, CloudWatch Logs, and ECR (reduces NAT exposure and keeps traffic on AWS backbone).
- **API Throttling & Input Validation**: API Gateway rate/burst limits + ASP.NET Core `FluentValidation` rejecting malformed payloads (`422`) and oversize requests.
- **Sensitive Data Handling**: Structured Serilog/Microsoft.Extensions.Logging destructuring filters mask `tax_id`, `iban`, `authorization`, and raw document excerpts in CloudWatch Logs.
- **Append-Only Audit**: `Audit Service` task IAM role explicitly denies `dynamodb:UpdateItem` and `dynamodb:DeleteItem` on `orbit-{env}-audit-events`; AWS **CloudTrail** records all AWS control-plane and data-plane IAM activity.

---

## 6. Secure CI/CD, Container & Dependency Scanning

- **No Static Cloud Keys**: GitHub Actions authenticates to AWS via **GitHub OIDC Federation**.
- **Dependency Vulnerability Scanning**: NuGet (`dotnet list package --vulnerable` / Dependabot), Python (`pip-audit`), and npm (`npm audit`) run on every PR.
- **Container Image Scanning**: Docker images built for `.NET 10` microservices (using Microsoft chiseled/distroless non-root runtime images) and Python Strands are scanned with **Amazon ECR Enhanced Scanning / Trivy** before promotion; `CRITICAL`/`HIGH` unpatched CVEs fail the release gate.
