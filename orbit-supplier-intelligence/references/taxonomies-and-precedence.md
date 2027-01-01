# Controlled Taxonomies, Risk Dimensions, and Outcome Precedence

This reference summarizes the controlled vocabularies and precedence rules for **ORBIT Supplier Intelligence**. For full decision rules and boundary edge cases, refer to the authoritative product specification (`PRODUCT_SPECIFICATION.md`, Sections D–G).

---

## 1. Document Type Taxonomy

- `COMPANY_REGISTRATION` — Incorporation certificate, commercial registry extract, articles of association.
- `TAX_CERTIFICATE` — VAT/GST/EIN registration, W-8/W-9, tax clearance.
- `BANK_VERIFICATION` — Bank confirmation letter, voided check, IBAN/SWIFT confirmation.
- `INSURANCE_CERTIFICATE` — General/public liability, cyber, or professional indemnity certificate (COI).
- `COMPLIANCE_CERTIFICATION` — ISO 27001, SOC 2, ISO 9001, industry permits.
- `BUSINESS_LICENSE` — Operating permit, municipal/trade license.
- `SUPPLIER_AGREEMENT` — MSA, NDA, signed vendor declaration, SLA.
- `IDENTITY_OR_GOVERNANCE` — UBO declaration, director list, sanctions self-attestation.
- `OTHER_SUPPORTING` — Brochures, unverified emails, invoices.
- `UNCLASSIFIED` — Document cannot be reliably classified.

---

## 2. Extraction Confidence, Legibility, and Epistemic Status

### Standardized Extraction Confidence (`confidence`)
- `HIGH`: Clear, legible extraction eligible for automatic documentary rule evaluation (subject to consistency, currency, and threshold checks).
- `MEDIUM`: Minor formatting, layout, or OCR uncertainty; cannot automatically satisfy mandatory criteria (`HUMAN_REVIEW_REQUIRED` when decision-relevant).
- `LOW`: Degraded or partial extraction; cannot automatically satisfy mandatory criteria (`HUMAN_REVIEW_REQUIRED` when decision-relevant).
- `UNREADABLE`: Text cannot be extracted (raster scan without OCR, corrupted, or password-protected).

### Legibility Status (`legibility_status`)
- `LEGIBLE` (absent expected fields recorded as `NOT_FOUND`, never guessed)
- `DEGRADED_PARTIAL`
- `UNREADABLE` (with optional `unreadable_reason`: `OCR_UNAVAILABLE`, `BLURRED_SCAN`, `CORRUPTED_FILE`, `PASSWORD_PROTECTED`)

### Epistemic Status (`epistemic_status`)
- `EXTRACTED_FROM_DOCUMENT` (`HIGH` confidence) — Directly extracted from a relevant submitted document with full provenance; does **not** authenticate external genuineness.
- `LOW_CONFIDENCE_EXTRACTION` (`MEDIUM` or `LOW` confidence) — Cannot satisfy mandatory criteria automatically.
- `UNVERIFIED_CLAIM` — Uncorroborated statement (email, prompt, brochure, unsigned self-attestation); cannot satisfy mandatory criteria.
- `ASSUMPTION_REQUIRING_CONFIRMATION` — Operational assumption awaiting buyer confirmation; never invented document facts.

---

## 3. Cross-Document Verification Relationship Labels

- `CORROBORATES`
- `INCONSISTENT_REQUIRES_REVIEW` (minor variation, ambiguous legal-form/segmentation, or unexplained address/suite discrepancy)
- `CONTRADICTS` (high-confidence factual conflict on core entity name, same-scheme identifier, or comparable entity/address-role country)
- `DUPLICATE_DOCUMENT`
- `EXPIRED_AS_OF_EVAL_DATE` (`expiry_date < evaluation_date` on `HIGH`-confidence extracted dates)
- `SUPERSEDED`

*(Additional temporal flags: `EXPIRING_SOON` only when a buyer-configured warning window is supplied, `NOT_YET_EFFECTIVE`, and `TEMPORAL_ANOMALY`.)*

---

## 4. Policy Criterion Attributes and Rule Statuses

### Criterion Modifiers
- `is_mandatory`: `true` | `false` (`false` requires `blocking_behavior: ADVISORY`; `true` must use `BLOCKING`, `REVIEW_REQUIRED`, or `RESUBMISSION_REQUIRED`).
- `blocking_behavior`: `BLOCKING` | `REVIEW_REQUIRED` | `RESUBMISSION_REQUIRED` | `ADVISORY`.
- `missing_evidence_effect`: `RESUBMISSION_ALLOWED` (default) | `IMMEDIATE_BLOCK` (only when explicitly required by buyer policy).

### Seven Standardized Rule Statuses
- `SATISFIED`
- `PARTIALLY_SATISFIED` (compound criteria only; **cannot** pass a mandatory criterion)
- `UNMET_MISSING_EVIDENCE` (`MISSING_DOCUMENT` or `NOT_FOUND`; retains gap classification even when `IMMEDIATE_BLOCK` triggers `BLOCKED_BY_POLICY`)
- `FAILED_EXPIRED`
- `FAILED_CONTRADICTION`
- `FAILED_INSUFFICIENT`
- `NOT_EVALUABLE` (`AMBIGUOUS_POLICY`, `CONTRADICTORY_POLICY`, `MISSING_CONTEXT`, `DOCUMENT_UNREADABLE`, or out-of-scope external check)

---

## 5. Three Separated Risk Dimensions

1. **Evidence Confidence:** `HIGH` | `MEDIUM` | `LOW` | `UNVERIFIABLE`
2. **Policy Compliance Status:** `COMPLIANT` | `NON_COMPLIANT_CONFIRMED` | `INDETERMINATE_MISSING_EVIDENCE` | `INDETERMINATE_LOW_CONFIDENCE` | `NOT_EVALUABLE`
3. **Risk Severity:** `Critical` | `High` | `Medium` | `Low` | `Informational`

Missing evidence must never be reported as confirmed factual non-compliance (`NON_COMPLIANT_CONFIRMED`); it remains `INDETERMINATE_MISSING_EVIDENCE` with `evidence_confidence: UNVERIFIABLE`.

---

## 6. Strict Outcome Precedence (`1 → 2 → 3 → 4`)

| Precedence | Outcome | Summary Condition |
|---|---|---|
| **1** | `BLOCKED_BY_POLICY` | Confirmed breach of a `BLOCKING` rule (`FAILED_EXPIRED`, `FAILED_CONTRADICTION`, `FAILED_INSUFFICIENT`), or `UNMET_MISSING_EVIDENCE` (or incomplete blocking sub-element) with `missing_evidence_effect: IMMEDIATE_BLOCK`, or policy-designated `BLOCKING` tampering/contradiction. |
| **2** | `HUMAN_REVIEW_REQUIRED` | Not Precedence 1, and any `REVIEW_REQUIRED` failure (`FAILED_*`, `PARTIALLY_SATISFIED` review/confidence sub-element, or `NOT_EVALUABLE` incl. `UNREADABLE`), unresolved `CONTRADICTS` / `INCONSISTENT_REQUIRES_REVIEW`, `MEDIUM`/`LOW` confidence or `DEGRADED_PARTIAL` on mandatory/policy-relevant/decision-critical/buyer-designated review evidence, `NOT_EVALUABLE` policy ambiguity/missing context/external check, `ConflictResolutionLog` divergence, non-`BLOCKING` `PROMPT_INJECTION_DETECTED`, buyer-mandated review for `assessment_type`, or missing buyer policy. |
| **3** | `ADDITIONAL_EVIDENCE_REQUIRED` | Not Precedence 1 or 2, and mandatory `RESUBMISSION_REQUIRED` rules have `UNMET_MISSING_EVIDENCE`, missing-only `PARTIALLY_SATISFIED`, wholly `UNREADABLE` `NOT_EVALUABLE`, or remediable `FAILED_INSUFFICIENT` / non-blocking `FAILED_EXPIRED` permitting resubmission. |
| **4** | `ELIGIBLE_FOR_APPROVAL` | Precedence 1–3 all clear, buyer policy supplied, all mandatory rules `SATISFIED` with `HIGH`-confidence `EXTRACTED_FROM_DOCUMENT` evidence, zero missing/expired/contradictory/injection/role-conflict triggers, and zero unresolved `Critical`/`High` or Precedence 1–3-linked `Medium` findings. |
