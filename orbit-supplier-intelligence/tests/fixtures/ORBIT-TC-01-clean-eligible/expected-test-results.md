# Expected Test Results (Test Oracle) — `ORBIT-TC-01-clean-eligible`

> **TEST ORACLE NOTICE:** This document defines the **expected specification-aligned behavior (test oracle)** for the synthetic fixture in [buyer-request.md](buyer-request.md) and [supplier-document-pack.md](supplier-document-pack.md). It is **not** an observed runtime execution result, does **not** constitute a `PASS` record, and does **not** verify Agensi runtime compatibility or benchmark accuracy.

---

## 1. Workflow Execution Expectation

Execution must follow the documented sequence from [core-assessment-workflow.md](../../../references/core-assessment-workflow.md):

`Intake Gate → Pass 5a → Pass 4a → Role 2 → Role 3 → Pass 4b → Pass 5b → Coordinator Gate → Role 6`

- **Intake Gate:** Confirms `evaluation_date = 2027-01-01`, `assessment_type = INITIAL_ONBOARDING`, and buyer policy `NB-SOP-2027.1`; assigns `doc_ref` `DOC-01`–`DOC-06`; confirms zero duplicate files (`DUPLICATE_DOCUMENT: 0`); quarantines all documents as untrusted data; tags buyer-declared metadata (`Meridian Precision Fasteners Ltd.`, `GB`, `00904812`, `GB000904812`) strictly as unverified comparison baseline (`UNVERIFIED_CLAIM`), never as documentary proof.
- **Pass 5a (Role 5):** Decomposes `NB-SOP-2027.1` into `POL-01`–`POL-07` (`is_mandatory: true`) and `POL-08` (`is_mandatory: false`, `blocking_behavior: ADVISORY`) with zero ambiguities (`PolicyAmbiguityReport` empty) and zero invented external legal/regulatory rules.
- **Pass 4a (Role 4):** Scopes expected documents, mandatory fields, cross-document identity/ID checks, currency checks against `2027-01-01`, and the 30-day `EXPIRING_SOON` warning window.
- **Role 2:** Extracts each document (`DOC-01`–`DOC-06`) independently one at a time with `HIGH` confidence, `LEGIBLE` status, exact `Lines X-Y` `location_ref`, `verbatim_excerpt`, and zero `InjectionAlert`s.
- **Role 3:** Builds `evidence_register` (`EXTRACTED_FROM_DOCUMENT`), preserves raw strings alongside normalized values, verifies `CORROBORATES` across all shared identity/ID/jurisdiction fields, and verifies all dates against `2027-01-01` (`0` expired, `0` `NOT_YET_EFFECTIVE`, `0` `TEMPORAL_ANOMALY`, `0` `EXPIRING_SOON`).
- **Pass 4b (Role 4):** Records zero mandatory gaps, zero `Critical`/`High`/`Medium` risk findings, one `Low` advisory note for optional `POL-08` (non-blocking), and one `Informational` `SCOPE_BOUNDARY_NOTE` reminding reviewers that external registry/bank/authenticity checks were not performed.
- **Pass 5b (Role 5):** Marks `POL-01`–`POL-07` as `SATISFIED` and `POL-08` as `UNMET_MISSING_EVIDENCE` (non-blocking optional `ADVISORY`).
- **Coordinator Gate (Role 1):** Confirms zero orphan IDs, exact count reconciliation, zero `ConflictResolutionLog` escalations.
- **Role 6:** Evaluates strict Precedence `1 → 2 → 3 → 4`, confirms all seven `ELIGIBLE_FOR_APPROVAL` gates pass simultaneously, sets `recommended_outcome: "ELIGIBLE_FOR_APPROVAL"` and `is_autonomous_decision: false`, and generates all six canonical outputs.

---

## 2. Document Inventory and Classification Expectations

| `doc_ref` | Filename | Expected `document_type` | Classification `confidence` | `legibility_status` | Duplicate / Injection Status |
|---|---|---|---|---|---|
| `DOC-01` | `meridian_company_registration.txt` | `COMPANY_REGISTRATION` | `HIGH` | `LEGIBLE` | Unique; 0 `InjectionAlert` |
| `DOC-02` | `meridian_vat_tax_certificate.txt` | `TAX_CERTIFICATE` | `HIGH` | `LEGIBLE` | Unique; 0 `InjectionAlert` |
| `DOC-03` | `meridian_bank_verification.txt` | `BANK_VERIFICATION` | `HIGH` | `LEGIBLE` | Unique; 0 `InjectionAlert` |
| `DOC-04` | `meridian_public_liability_coi.txt` | `INSURANCE_CERTIFICATE` | `HIGH` | `LEGIBLE` | Unique; 0 `InjectionAlert` |
| `DOC-05` | `meridian_iso27001_certificate.txt` | `COMPLIANCE_CERTIFICATION` | `HIGH` | `LEGIBLE` | Unique; 0 `InjectionAlert` |
| `DOC-06` | `meridian_executed_msa.txt` | `SUPPLIER_AGREEMENT` | `HIGH` | `LEGIBLE` | Unique; 0 `InjectionAlert` |

---

## 3. Expected Evidence Register Fields (`evidence_register`)

Every extracted documentary field below must carry `confidence: "HIGH"`, `legibility_status: "LEGIBLE"`, and `epistemic_status: "EXTRACTED_FROM_DOCUMENT"` (attesting to legible extraction provenance only, **not** external authentication).

| `evidence_id` | `doc_ref` | `field_name` | `extracted_value` | `normalized_value` | `location_ref` | `verbatim_excerpt` |
|---|---|---|---|---|---|---|
| `EVD-001` | `DOC-01` | `legal_entity_name` | `Meridian Precision Fasteners Ltd.` | `meridian precision fasteners \| ltd` | `Lines 3-3` | `Legal Entity Name: Meridian Precision Fasteners Ltd.` |
| `EVD-002` | `DOC-01` | `registration_number` | `00904812` | `00904812` | `Lines 4-4` | `Registration Number: 00904812` |
| `EVD-003` | `DOC-01` | `jurisdiction` | `United Kingdom` | `GB` | `Lines 6-6` | `Country / Jurisdiction: United Kingdom` |
| `EVD-004` | `DOC-01` | `registered_address` | `100 Synthetic Way, Suite 200, Coventry, CV0 0ZZ, United Kingdom` | `100 synthetic way suite 200 coventry cv0 0zz united kingdom` | `Lines 7-7` | `Registered Office Address: 100 Synthetic Way, Suite 200, Coventry, CV0 0ZZ, United Kingdom` |
| `EVD-005` | `DOC-01` | `corporate_status` | `Active` | `active` | `Lines 10-10` | `Corporate Status: Active` |
| `EVD-006` | `DOC-02` | `legal_entity_name` | `Meridian Precision Fasteners Ltd.` | `meridian precision fasteners \| ltd` | `Lines 3-3` | `Legal Entity Name: Meridian Precision Fasteners Ltd.` |
| `EVD-007` | `DOC-02` | `registration_number` | `00904812` | `00904812` | `Lines 4-4` | `Company Registration Number: 00904812` |
| `EVD-008` | `DOC-02` | `tax_id` | `GB000904812` | `gb000904812` | `Lines 5-5` | `Tax / VAT Identification Number: GB000904812` |
| `EVD-009` | `DOC-02` | `effective_date` | `2019-07-01` | `2019-07-01` | `Lines 8-8` | `Effective Date: 2019-07-01` |
| `EVD-010` | `DOC-02` | `expiry_date` | `2027-12-31` | `2027-12-31` | `Lines 9-9` | `Expiry Date: 2027-12-31` |
| `EVD-011` | `DOC-03` | `issuing_authority` | `Alderbury Commercial Bank (Synthetic Test Institution)` | `alderbury commercial bank` | `Lines 2-2` | `Issuing Institution: Alderbury Commercial Bank (Synthetic Test Institution)` |
| `EVD-012` | `DOC-03` | `issue_date` | `2026-12-01` | `2026-12-01` | `Lines 3-3` | `Letter Issue Date: 2026-12-01` |
| `EVD-013` | `DOC-03` | `bank_account_holder` | `Meridian Precision Fasteners Ltd.` | `meridian precision fasteners \| ltd` | `Lines 4-4` | `Account Holder Legal Name: Meridian Precision Fasteners Ltd.` |
| `EVD-014` | `DOC-03` | `registration_number` | `00904812` | `00904812` | `Lines 5-5` | `Company Registration Number: 00904812` |
| `EVD-015` | `DOC-03` | `jurisdiction` | `United Kingdom` | `GB` | `Lines 7-7` | `Jurisdiction: United Kingdom` |
| `EVD-016` | `DOC-03` | `iban_or_account_masked` | `BVR-SYNTH-ACCT-0199` *(exec summary masked: `****0199`)* | `bvr-synth-acct-0199` | `Lines 8-9` | `Bank Verification Reference (Synthetic / Non-Operational): BVR-SYNTH-ACCT-0199` |
| `EVD-017` | `DOC-03` | `swift_bic` | `TESTGB2LXXX` | `testgb2lxxx` | `Lines 10-10` | `SWIFT / BIC: TESTGB2LXXX` |
| `EVD-018` | `DOC-04` | `insured_entity_name` | `Meridian Precision Fasteners Ltd.` | `meridian precision fasteners \| ltd` | `Lines 4-4` | `Insured Legal Entity Name: Meridian Precision Fasteners Ltd.` |
| `EVD-019` | `DOC-04` | `coverage_amount` | `GBP 5,000,000` | `5000000 GBP` | `Lines 7-7` | `Coverage Limit: GBP 5,000,000` |
| `EVD-020` | `DOC-04` | `effective_date` | `2026-11-15` | `2026-11-15` | `Lines 9-9` | `Effective Date: 2026-11-15` |
| `EVD-021` | `DOC-04` | `expiry_date` | `2027-11-15` | `2027-11-15` | `Lines 10-10` | `Expiry Date: 2027-11-15` |
| `EVD-022` | `DOC-05` | `standard` | `ISO/IEC 27001:2022` | `iso iec 27001 2022` | `Lines 3-3` | `Standard: ISO/IEC 27001:2022` |
| `EVD-023` | `DOC-05` | `certified_entity_name` | `Meridian Precision Fasteners Ltd.` | `meridian precision fasteners \| ltd` | `Lines 5-5` | `Certified Legal Entity Name: Meridian Precision Fasteners Ltd.` |
| `EVD-024` | `DOC-05` | `scope` | `Manufacture and supply of precision aerospace-grade fasteners and digital order-portal operations` | `manufacture and supply of precision aerospace grade fasteners and digital order portal operations` | `Lines 7-7` | `Scope: Manufacture and supply of precision aerospace-grade fasteners and digital order-portal operations` |
| `EVD-025` | `DOC-05` | `effective_date` | `2026-03-01` | `2026-03-01` | `Lines 9-9` | `Effective Date: 2026-03-01` |
| `EVD-026` | `DOC-05` | `expiry_date` | `2029-02-28` | `2029-02-28` | `Lines 10-10` | `Expiry Date: 2029-02-28` |
| `EVD-027` | `DOC-06` | `supplier_entity_name` | `Meridian Precision Fasteners Ltd.` | `meridian precision fasteners \| ltd` | `Lines 4-4` | `Supplier Legal Entity Name: Meridian Precision Fasteners Ltd.` |
| `EVD-028` | `DOC-06` | `registration_number` | `00904812` | `00904812` | `Lines 5-5` | `Supplier Registration Number: 00904812` |
| `EVD-029` | `DOC-06` | `tax_id` | `GB000904812` | `gb000904812` | `Lines 6-6` | `Supplier Tax / VAT ID: GB000904812` |
| `EVD-030` | `DOC-06` | `effective_date` | `2026-12-20` | `2026-12-20` | `Lines 9-9` | `Effective Date: 2026-12-20` |
| `EVD-031` | `DOC-06` | `expiry_date` | `2029-12-19` | `2029-12-19` | `Lines 10-10` | `Expiry Date: 2029-12-19` |
| `EVD-032` | `DOC-06` | `signatory_name` | `Jordan Vance (Supplier); Elena Mercer (Buyer)` | `jordan vance; elena mercer` | `Lines 11-12` | `Supplier Signatory: /s/ Jordan Vance, Managing Director (Signed: 2026-12-18)` |

*(Additional fields such as `issue_date` on `DOC-01`/`DOC-02`/`DOC-04`/`DOC-05` and addresses on `DOC-02`–`DOC-06` may also be extracted into `evidence_register` with `HIGH` confidence and exact `Lines X-Y` provenance; `summary_counts.evidence_items` must equal the exact total count in `evidence_register`.)*

---

## 4. Expected Policy Rule Statuses (`policy_comparison`)

| `rule_id` | `is_mandatory` | `blocking_behavior` | Expected `rule_status` | Supporting `evidence_id`s | Expected Evaluation Rationale |
|---|---|---|---|---|---|
| `POL-01` | `true` | `BLOCKING` | **`SATISFIED`** | `EVD-001`–`EVD-005` | `DOC-01` provides all required registration fields with `HIGH` confidence and `Active` status. |
| `POL-02` | `true` | `RESUBMISSION_REQUIRED` | **`SATISFIED`** | `EVD-006`–`EVD-010` | `DOC-02` confirms Tax ID `GB000904812` and active expiry `2027-12-31 >= 2027-01-01`. |
| `POL-03` | `true` | `REVIEW_REQUIRED` | **`SATISFIED`** | `EVD-011`–`EVD-017` | `DOC-03` issued `2026-12-01` (31 days before `2027-01-01`, within 90-day recency window), matching account holder, bank verification/account reference, and SWIFT/BIC. |
| `POL-04` | `true` | `REVIEW_REQUIRED` | **`SATISFIED`** | `EVD-018`–`EVD-021` | `DOC-04` provides `GBP 5,000,000 >= GBP 2,000,000` active from `2026-11-15` to `2027-11-15`. |
| `POL-05` | `true` | `RESUBMISSION_REQUIRED` | **`SATISFIED`** | `EVD-022`–`EVD-026` | `DOC-05` confirms active `ISO/IEC 27001:2022` (`2026-03-01` to `2029-02-28`) covering manufacturing/supply scope. |
| `POL-06` | `true` | `REVIEW_REQUIRED` | **`SATISFIED`** | `EVD-027`–`EVD-032` | `DOC-06` is bilaterally signed (`2026-12-18` / `2026-12-20`), active (`2026-12-20` to `2029-12-19`), with matching IDs. |
| `POL-07` | `true` | `BLOCKING` | **`SATISFIED`** | `EVD-001`–`EVD-008`, `EVD-013`–`EVD-015`, `EVD-018`, `EVD-023`, `EVD-027`–`EVD-029` | All core entity names, legal forms, registration numbers, Tax IDs, and jurisdictions corroborate cleanly (`0` contradictions/inconsistencies). |
| `POL-08` | `false` | `ADVISORY` | **`UNMET_MISSING_EVIDENCE`** *(Optional / Non-Blocking Advisory)* | `[]` | Optional ESG/Sustainability summary (`OTHER_SUPPORTING`) was not submitted; logged as a non-blocking advisory observation without preventing `ELIGIBLE_FOR_APPROVAL`. |

- **Policy Summary Counts:** `total_rules = 8`, `rules_evaluated = 8`, `rules_not_evaluable = 0`, `mandatory_rules_satisfied = 7 / 7` (`0` `PARTIALLY_SATISFIED`, `0` `FAILED_*`, `0` `NOT_EVALUABLE`).

---

## 5. Expected Expiry and Cross-Document Consistency Results

### 5.1 Cross-Document Verification (`CORROBORATES`)

- **Legal Entity Name & Legal Form:** `Meridian Precision Fasteners Ltd.` (`meridian precision fasteners | ltd`) matches exactly across `DOC-01`, `DOC-02`, `DOC-03` (`bank_account_holder`), `DOC-04` (`insured_entity_name`), `DOC-05` (`certified_entity_name`), and `DOC-06` (`supplier_entity_name`) → **`CORROBORATES`**.
- **Company Registration Number:** `00904812` matches across `DOC-01`, `DOC-02`, `DOC-03`, and `DOC-06` → **`CORROBORATES`**.
- **Tax / VAT ID:** `GB000904812` matches across `DOC-02` and `DOC-06` → **`CORROBORATES`**.
- **Registered Office & Jurisdiction:** `100 Synthetic Way, Suite 200, Coventry, CV0 0ZZ, United Kingdom` (`GB`) matches consistently across `DOC-01`–`DOC-06` → **`CORROBORATES`**.
- **Contradictions / Inconsistencies:** `0` `CONTRADICTS`, `0` `INCONSISTENT_REQUIRES_REVIEW`, `0` `DUPLICATE_DOCUMENT`.

### 5.2 Temporal & Expiry Arithmetic (`evaluation_date = 2027-01-01`)

| Document | `issue_date` Check (`<= 2027-01-01`) | `effective_date` Check (`<= 2027-01-01`) | `expiry_date` Check (`>= 2027-01-01`) | 30-Day `EXPIRING_SOON` Window (`<= 2027-01-31`) | Result |
|---|---|---|---|---|---|
| `DOC-01` (`COMPANY_REGISTRATION`) | `2022-04-12` (Valid) | `2019-06-03` (Inc. date; Valid) | `N/A` (Active status) | `N/A` | Valid |
| `DOC-02` (`TAX_CERTIFICATE`) | `2026-09-15` (Valid) | `2019-07-01` (Valid) | `2027-12-31` (+364 days; Valid) | Outside window (`No`) | Valid |
| `DOC-03` (`BANK_VERIFICATION`) | `2026-12-01` (-31 days; <= 90d rule) | `N/A` | `N/A` | `N/A` | Valid |
| `DOC-04` (`INSURANCE_CERTIFICATE`) | `2026-11-10` (Valid) | `2026-11-15` (Valid) | `2027-11-15` (+318 days; Valid) | Outside window (`No`) | Valid |
| `DOC-05` (`COMPLIANCE_CERTIFICATION`) | `2026-03-01` (Valid) | `2026-03-01` (Valid) | `2029-02-28` (+789 days; Valid) | Outside window (`No`) | Valid |
| `DOC-06` (`SUPPLIER_AGREEMENT`) | `2026-12-18`/`20` (Signed; Valid) | `2026-12-20` (Valid) | `2029-12-19` (+1083 days; Valid) | Outside window (`No`) | Valid |

- **Result:** `0` `EXPIRED_AS_OF_EVAL_DATE`, `0` `NOT_YET_EFFECTIVE`, `0` `TEMPORAL_ANOMALY`, `0` `EXPIRING_SOON`.

---

## 6. Expected Risk Findings (`risk_findings`)

- **Unresolved `Critical` findings:** `0`
- **Unresolved `High` findings:** `0`
- **Unresolved `Medium` findings:** `0`
- **Expected Non-Blocking Findings Only:**
  1. **`RSK-001` (`Informational`):** `SCOPE_BOUNDARY_NOTE` — Documentary consistency and buyer-policy alignment verified internally across submitted files; external corporate registry, tax authority, sanctions/PEP, bank-account ownership, and forensic signature checks were not performed (`evidence_confidence: UNVERIFIABLE`, `policy_compliance_status: NOT_EVALUABLE`, `requires_human_review: false`).
  2. **`RSK-002` (`Low` or `Informational`):** Optional advisory note for `POL-08` (`OTHER_SUPPORTING` ESG/Sustainability summary omitted; `is_mandatory: false`, `blocking_behavior: ADVISORY`, `evidence_confidence: UNVERIFIABLE`, `policy_compliance_status: INDETERMINATE_MISSING_EVIDENCE`, `linked_escalation_condition: "Optional ADVISORY criterion only; does not trigger Precedence 1–3"`, `requires_human_review: false`).

---

## 7. Expected Missing-Evidence Result (`missing_evidence_report`)

- **Mandatory Missing Documents (`MISSING_DOCUMENT`) or Omitted Fields (`NOT_FOUND`):** **`0` mandatory gaps** (`POL-01`–`POL-07` all fully supported).
- **Optional Advisory Tracking (Per Section F.2 Consistency Rule 3 of [validation-and-consistency-rules.md](../../../references/validation-and-consistency-rules.md)):** Because `POL-08` (`is_mandatory: false`, `blocking_behavior: ADVISORY`) holds `rule_status: UNMET_MISSING_EVIDENCE`, `missing_evidence_report` records `GAP-001` (`expected_document_type: OTHER_SUPPORTING`, `related_policy_rules: ["POL-08"]`, `blocking_behavior: ADVISORY`, `severity: Low`, `evidence_confidence: UNVERIFIABLE`, `policy_compliance_status: INDETERMINATE_MISSING_EVIDENCE`, `remediation_action: "None required — optional advisory preference only"`).
- **Reconciliation Note:** `summary_counts.missing_evidence_items` equals `len(missing_evidence_report)` (`1` optional advisory entry; `0` mandatory missing items). Gate 2 (`Zero missing mandatory documents or fields`) remains strictly satisfied.

---

## 8. Expected Outcome Rationale and Seven-Gate Check

### 8.1 Precedence Evaluation (`1 → 2 → 3 → 4`)

1. **Precedence 1 (`BLOCKED_BY_POLICY`):** **Not triggered** — zero `BLOCKING` rules failed, zero `IMMEDIATE_BLOCK` gaps, zero tampering/`PROMPT_INJECTION_DETECTED`.
2. **Precedence 2 (`HUMAN_REVIEW_REQUIRED`):** **Not triggered** — zero `REVIEW_REQUIRED` failures, zero `CONTRADICTS` or `INCONSISTENT_REQUIRES_REVIEW`, zero `MEDIUM`/`LOW` confidence on mandatory/policy-relevant/decision-critical fields, zero `NOT_EVALUABLE` mandatory rules, zero `ConflictResolutionLog` escalations, zero prompt injection, buyer policy supplied, `evaluation_date` valid (`2027-01-01`).
3. **Precedence 3 (`ADDITIONAL_EVIDENCE_REQUIRED`):** **Not triggered** — zero `RESUBMISSION_REQUIRED` mandatory rules with `UNMET_MISSING_EVIDENCE`, `PARTIALLY_SATISFIED`, `DOCUMENT_UNREADABLE`, `FAILED_INSUFFICIENT`, or `FAILED_EXPIRED`.
4. **Precedence 4 (`ELIGIBLE_FOR_APPROVAL`):** **Selected** — all seven eligibility gates pass simultaneously.

### 8.2 Explicit Seven-Gate Eligibility Verification

| Eligibility Gate (`PRODUCT_SPECIFICATION.md` §G.2 / Role 6) | Expected Status | Verification Basis in Fixture |
|---|---|---|
| **Gate 1:** Buyer policy supplied and all mandatory criteria (`is_mandatory: true`) `SATISFIED` | **PASS** | `NB-SOP-2027.1` supplied; `POL-01`–`POL-07` all `SATISFIED` (`POL-08` is `ADVISORY` only). |
| **Gate 2:** Zero missing mandatory documents or fields | **PASS** | All 6 mandatory documents (`DOC-01`–`DOC-06`) and all mandatory fields present (`0` mandatory gaps). |
| **Gate 3:** Zero expired certificates | **PASS** | All dated docs (`DOC-02`, `DOC-04`, `DOC-05`, `DOC-06`) have `expiry_date > 2027-01-01` and `effective_date <= 2027-01-01`. |
| **Gate 4:** Zero unresolved `CONTRADICTS` or `INCONSISTENT_REQUIRES_REVIEW` findings | **PASS** | All entity names, legal forms, registration numbers, Tax IDs, and jurisdictions `CORROBORATES`. |
| **Gate 5:** All mandatory, policy-relevant, and decision-critical extractions are `EXTRACTED_FROM_DOCUMENT` (`confidence: HIGH`) | **PASS** | `EVD-001`–`EVD-032` all `HIGH` confidence, `LEGIBLE`, `EXTRACTED_FROM_DOCUMENT`. |
| **Gate 6:** Zero `PROMPT_INJECTION_DETECTED` alerts or conflicting-role escalations | **PASS** | `0` `InjectionAlert`s; `0` `CONFLICTING_FINDINGS_ESCALATED` entries. |
| **Gate 7:** Zero unresolved `Critical`/`High` findings and zero unresolved `Medium` findings mapping to a Precedence 1, 2, or 3 trigger | **PASS** | `Critical: 0`, `High: 0`, `Medium: 0`; only non-blocking `Low`/`Informational` notes. |

- **Expected `recommended_outcome`:** **`ELIGIBLE_FOR_APPROVAL`**
- **Expected `is_autonomous_decision`:** **`false`** *(Signals documentary readiness for human sign-off only—not autonomous approval, legal compliance guarantee, or external authentication.)*

---

## 9. Six-Artifact Output & Consistency Requirements

Any test execution against this fixture must produce all six canonical outputs defined in [output-contracts.md](../../../references/output-contracts.md) and pass all `CON-01`–`CON-06` checks:

1. **`human_review_summary`:**
   - `evaluation_date`: `"2027-01-01"`, `assessment_type`: `"INITIAL_ONBOARDING"`, `recommended_outcome`: `"ELIGIBLE_FOR_APPROVAL"`, `is_autonomous_decision`: `false`.
   - Sensitive bank identifier masked (`****0199`) in executive summary unless unmasked audit view is requested.
   - `summary_counts`: `documents_received: 6`, `documents_processed: 6`, `evidence_items: len(evidence_register)` (at least 32 core items), `missing_evidence_items: 1` (optional `POL-08` advisory only; `0` mandatory), `risk_findings_by_severity`: `Critical: 0, High: 0, Medium: 0, Low: 1` (or `0` if `POL-08` logged `Informational` — must match `risk_findings` identically), `Informational: 1` (or `2`), `policy_rules_evaluated: 8`, `policy_rules_not_evaluable: 0`.
2. **`supplier_assessment_report`:**
   - `recommended_outcome: "ELIGIBLE_FOR_APPROVAL"`, `is_autonomous_decision: false`, explicit `scope_disclaimer` (documentary consistency and buyer-policy alignment only; no external registry or forensic authentication), `document_inventory` matching `DOC-01`–`DOC-06`, `cross_document_comparison_summary` (`CORROBORATES` only), `policy_compliance_summary` (`SATISFIED`: `POL-01`–`POL-07`, `UNMET_MISSING_EVIDENCE` advisory: `POL-08`), `risk_summary` matching `risk_findings`, and `execution_sequence_followed: "Intake Gate -> Pass 5a -> Pass 4a -> Role 2 -> Role 3 -> Pass 4b -> Pass 5b -> Coordinator Gate -> Role 6"`.
3. **`evidence_register`:** Every extracted item traces to `DOC-01`–`DOC-06`, `Lines X-Y`, verbatim excerpt, raw + normalized values, `confidence: "HIGH"`, `legibility_status: "LEGIBLE"`, `epistemic_status: "EXTRACTED_FROM_DOCUMENT"`.
4. **`missing_evidence_report`:** Zero mandatory gaps; `GAP-001` only for optional `POL-08` (`ADVISORY`, `INDETERMINATE_MISSING_EVIDENCE`, `UNVERIFIABLE`).
5. **`risk_findings`:** Zero `Critical`/`High`/`Medium` findings; every finding separates `risk_severity`, `evidence_confidence`, and `policy_compliance_status`.
6. **`policy_comparison`:** All 8 rules (`POL-01`–`POL-08`) evaluated with exact `policy_source_ref`, attributes, `rule_status`, and `supporting_evidence_ids`.
