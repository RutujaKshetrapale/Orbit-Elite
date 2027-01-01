# Standalone Runtime Assumptions and ORBIT-ELITE Isolation

This skill is designed to run **independently inside an Agensi session** with zero dependencies on the `ORBIT-ELITE` enterprise platform, developer-hosted servers, AWS infrastructure, external databases, developer-managed authentication, or external REST APIs.

---

## 1. Agensi Runtime Capabilities Requiring Validation

The following environment assumptions (`A-01`–`A-07`, aligned with `PRODUCT_SPECIFICATION.md` Section J.1) remain **unverified** until tested in the target Agensi runtime:

| ID | Capability Area | Question Requiring Validation | Safe Fallback Until Verified |
|---|---|---|---|
| **A-01** | **Document Ingestion** | How does Agensi deliver `PDF`, `DOCX`, and `TXT` files (inline text, workspace paths, attachments, or tool calls)? | Restrict verified support to formats reliably delivered by the runtime. |
| **A-02** | **Code Execution** | Does Agensi permit local Python execution (`pypdf`, `pdfplumber`, `python-docx`), or is execution prompt/tool-only? | Use Agensi's built-in readers and apply deterministic rules as strict structured-table logic (never claim code-enforced determinism if no code ran). |
| **A-03** | **PDF Page Tracking** | Does PDF reading preserve exact 1-indexed page numbers? | Record `location_unavailable` rather than guessing page numbers. |
| **A-04** | **OCR / Vision Inspection** | Can Agensi read scanned/image-only PDFs via OCR or multimodal page rendering? | Mark scanned/image-only PDFs `confidence: UNREADABLE` and `legibility_status: UNREADABLE` (`unreadable_reason: OCR_UNAVAILABLE`) and route via Precedence 2/3. |
| **A-05** | **Output File Export** | Can the skill write `.md` / `.json` output artifacts to a workspace, or only return chat responses? | Emit structured Markdown and fenced JSON blocks directly in the response. |
| **A-06** | **Subagent Orchestration** | Can an Agensi skill invoke isolated subagents, or must all six logical roles run in one session? | Execute the six logical roles as strict sequential phases with isolated intermediate state in one session. |
| **A-07** | **Current Date Injection** | Does Agensi supply a trusted current system date for `evaluation_date`? | Require the user to confirm `evaluation_date` (`YYYY-MM-DD`) at intake; mark expiry rules `NOT_EVALUABLE` (`MISSING_CONTEXT`) if absent. |

### Packaging & Marketplace Format Assumptions (Also Pending Validation)

- Whether Agensi expects specific YAML frontmatter fields beyond `name` and `description` in `SKILL.md`.
- Whether Agensi requires an additional marketplace manifest file alongside `SKILL.md` when packaging.
- Maximum file size, page count, and context-window ceilings in the target Agensi runtime.

---

## 2. Explicit Non-Dependencies (ORBIT-ELITE Exclusion Boundary)

ORBIT Supplier Intelligence **must never** assume, invoke, or depend on any component of `ORBIT-ELITE`:

- No `.NET 10` microservices (`SupplierService`, `AuditService`, `DocumentService`, `EvidenceService`, `PolicyService`, `ApprovalService`).
- No React SPA frontend, AWS CDK infrastructure, ECS Fargate, Bedrock AgentCore, or AWS Step Functions.
- No DynamoDB tables, S3 buckets, Cognito JWT auth, Cedar policies, EventBridge buses, or ERP webhooks.
