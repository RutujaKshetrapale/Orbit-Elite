# User Personas — ORBIT

ORBIT enforces strict Role-Based Access Control (RBAC) mapped to Amazon Cognito groups/claims. Every persona maps to specific capabilities and governance boundaries.

---

## 1. Persona Matrix

| Persona | Cognito Role | Primary Goal | Key Permissions | Explicit Restrictions |
|---|---|---|---|---|
| **Procurement Onboarding Analyst** | `PROCUREMENT_ANALYST` | Assemble complete vendor evidence packages quickly | Create Suppliers/Cases, upload Documents, trigger Investigations, view Case status & missing evidence | Cannot `APPROVE` or `REJECT` Cases; cannot modify Policies |
| **Compliance & Risk Reviewer** | `COMPLIANCE_REVIEWER` | Investigate discrepancies, validate findings, and govern decisions | Read all Cases/Docs/Evidence Graphs, annotate findings, execute `REQUEST_ADDITIONAL_EVIDENCE`, `REJECT`, or `APPROVE` (if also `APPROVER` and not Case creator) | Cannot edit/delete Audit Events; cannot approve own submitted Cases (SoD) |
| **Senior Governance Approver** | `APPROVER` | Final accountability for supplier risk sign-off | Execute `APPROVE`, `REJECT`, `REQUEST_ADDITIONAL_EVIDENCE` on `AWAITING_HUMAN_REVIEW` cases | Cannot bypass `BLOCKED_BY_POLICY` in MVP; cannot alter extraction/policy logs |
| **Policy & Governance Admin** | `POLICY_ADMIN` | Maintain deterministic compliance rules & checklists | Create/version/activate Policy definitions, inspect rule hit rates | Cannot unilaterally approve a blocked supplier case without following case governance |
| **Internal / External Auditor** | `AUDITOR` | Verify regulatory compliance, traceability, and AI governance | Read-only access to all Cases, Documents, Policy Evaluations, Agent Executions (including token costs), and Audit Trails | Zero write/mutation permissions across the entire platform |
| **External Integration Consumer** | `INTEGRATION_SERVICE` | Consume approved domain webhooks and report delivery metadata | Read allowed case summaries/expiring docs; post integration delivery/ticket metadata callbacks | Cannot read raw S3 binaries, cannot trigger approvals/rejections, cannot alter policies |

---

## 2. Detailed Persona Profiles

### Persona 1: Maya Chen — Procurement Onboarding Analyst
- **Context**: Works in Global Procurement Operations handling 15–25 new vendor requests per week across EMEA and North America.
- **Pain Points**: Chasing vendors repeatedly because compliance teams reject packets one missing document at a time; wasting hours manually comparing registration numbers across 40-page PDFs.
- **How Maya Uses ORBIT**: Creates a supplier case, drags and drops vendor PDFs, sees within minutes which fields were extracted with low confidence and which mandatory documents are missing, and relies on EventBridge-driven reminders to get clean packets before compliance review.

### Persona 2: Marcus Vance — Compliance & Risk Reviewer / Approver
- **Context**: Senior Third-Party Risk Specialist accountable for preventing fraudulent onboarding, sanctions/compliance gaps, and audit findings.
- **Pain Points**: Reviewing black-box "AI risk scores" without knowing *why* a model flagged something; manually opening 6 tabs to verify bank details match corporate registration.
- **How Marcus Uses ORBIT**: Opens the Reviewer Queue sorted by severity and SLA. Inspects the Evidence Relationship Graph to immediately spot a `CONTRADICTS` edge between Bank Letter and Incorporation Certificate, clicks the citation to jump to page 2 of the PDF, checks the deterministic Policy Evaluation checklist, and submits a rationale-backed `REQUEST_ADDITIONAL_EVIDENCE` or `APPROVE`/`REJECT`.

### Persona 3: Priya Nair — Policy & Governance Administrator
- **Context**: Legal & Compliance Operations Lead who translates corporate procurement policies into enforceable rules.
- **Pain Points**: Engineering backlogs whenever a compliance rule changes (e.g., requiring ISO 27001 for Tier-1 IT vendors).
- **How Priya Uses ORBIT**: Versions a deterministic policy pack (`supplier-onboarding-it-high-risk@1.1.0`), validates it against sample test cases in CI/staging, and pins new cases to the active version while preserving historical cases pinned to `1.0.0`.

### Persona 4: David Alverez — Enterprise Internal Auditor
- **Context**: Conducts quarterly SOX/ISO procurement governance audits.
- **Pain Points**: Missing approval emails, undocumented policy exceptions, and inability to prove which version of an agreement was active when a vendor was approved.
- **How David Uses ORBIT**: Uses the read-only `AUDITOR` view to pull an immutable chronological `AuditEvent` export for sampled suppliers, verifying document hashes, exact policy rule versions evaluated, AI agent cost/execution metadata, and human approver identities.
