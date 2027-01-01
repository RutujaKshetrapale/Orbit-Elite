# Assessment Output Contracts and Traceability Standard

Every completed **ORBIT Supplier Intelligence** assessment produces **six coordinated outputs** with internally consistent IDs (`doc_ref`, `evidence_id`, `gap_id`, `finding_id`, `rule_id`).

*(Delivery format—saved `.md`/`.json` files vs. structured inline chat Markdown and JSON blocks—depends on verified Agensi runtime file-export support; see [runtime-assumptions.md](runtime-assumptions.md).)*

---

## 1. Six Required Outputs

| Output Artifact | Identifier | Purpose |
|---|---|---|
| **Human-Review Summary** | `human_review_summary` | Executive decision brief: supplier declared metadata, `evaluation_date`, `assessment_type`, `recommended_outcome`, `is_autonomous_decision: false`, ordered `outcome_rationale`, `summary_counts`, and `reviewer_action_checklist`. |
| **Supplier Assessment Report** | `supplier_assessment_report` | Master assessment dossier consolidating document inventory, cross-document comparison summary, policy compliance summary, risk summary, outcome rationale, and explicit assumptions/limitations. |
| **Evidence Register** | `evidence_register` | Structured inventory of all extracted facts and unverified claims with provenance, normalization, confidence, legibility, and epistemic status. |
| **Missing Evidence Report** | `missing_evidence_report` | Itemized list of `MISSING_DOCUMENT`, `NOT_FOUND` fields, expired certificates, and `UNREADABLE`/insufficient items tagged with `blocking_behavior` and `missing_evidence_effect`. |
| **Risk Findings** | `risk_findings` | Structured discrepancies, gaps, policy breaches, and security alerts (`PROMPT_INJECTION_DETECTED`) separating `risk_severity`, `evidence_confidence`, and `policy_compliance_status`. |
| **Policy Comparison** | `policy_comparison` | Rule-by-rule comparison against `PolicyCriteriaCatalog` plus any `PolicyAmbiguityReport` / `NOT_EVALUABLE` notices (or `NO_BUYER_POLICY_SUPPLIED` when running baseline hygiene checks). |

---

## 2. Provenance and Citation Standard

All findings must obey source-specific traceability without fabricating nonexistent excerpts:

- **Extracted Evidence (`evidence_register`):** Must record `evidence_id`, `doc_ref`, `filename`, `document_type`, `field_name`, `extracted_value`, `normalized_value`, `location_ref` (1-indexed page/section for PDF, heading/table/paragraph for DOCX, line range for TXT, or explicit `location_unavailable` if unsupported by runtime), `verbatim_excerpt`, `confidence`, `legibility_status`, and `epistemic_status`.
- **Missing Evidence (`missing_evidence_report`):** Must record `gap_id`, `gap_type`, expected document type or field, linked `rule_id`s, `blocking_behavior`, `missing_evidence_effect`, `severity`, `evidence_confidence` (`UNVERIFIABLE`), `policy_compliance_status` (`INDETERMINATE_MISSING_EVIDENCE`), and `remediation_action`.
- **Cross-Document Contradictions (`risk_findings`):** Must record `finding_id`, `linked_escalation_condition`, `affected_evidence_ids`, and side-by-side `comparison` citing both conflicting `doc_ref` and `location_ref` values.
- **Policy Evaluation & Ambiguity (`policy_comparison`):** Must record `rule_id`, `policy_source_ref`, `requirement_statement`, `is_mandatory`, `blocking_behavior`, `missing_evidence_effect`, `rule_status`, `supporting_evidence_ids`, and `explanation`.

---

## 3. Sensitive Data Handling in Outputs

- Sensitive identifiers (e.g., full IBAN/account numbers or tax IDs) should appear unmasked only where needed for cross-document discrepancy verification, and be masked (e.g., `****1234`) in executive summaries unless the buyer explicitly requests unmasked audit output.
- Every report must include an explicit scope note stating that review covers **internal documentary consistency and buyer-policy alignment**, not forensic document authentication or external registry verification.
