# Representative Input Example (Illustrative Only)

> **Note:** This is a synthetic, illustrative intake example aligned with the product specification (`PRODUCT_SPECIFICATION.md` Section H.3). It does **not** represent an executed assessment run or verified runtime test.

## 1. Buyer-Supplied Assessment Context

- **Assessment Type:** `INITIAL_ONBOARDING`
- **Evaluation Date:** `2027-01-01`
- **Supplier Declared Context (Unverified Baseline):**
  - **Legal Name:** Acme Precision Components Ltd.
  - **Country:** GB
  - **Tax ID:** GB123456789

## 2. Buyer-Supplied Policy Criteria (`TXT` / `MD`)

1. **Company Registration (`BLOCKING` / `RESUBMISSION_ALLOWED`):** Supplier must provide a Company Registration extract confirming legal entity name and registration number.
2. **Bank Account Verification (`REVIEW_REQUIRED` / `RESUBMISSION_ALLOWED`):** Supplier must provide a Bank Verification letter whose account holder matches the registered legal entity name.
3. **Tax Registration (`RESUBMISSION_REQUIRED` / `RESUBMISSION_ALLOWED`):** Supplier must submit an official VAT or Tax Registration Certificate.
4. **Public Liability Insurance (`REVIEW_REQUIRED` / `RESUBMISSION_ALLOWED`):** Supplier must hold active Public Liability Insurance of at least GBP 2,000,000 as of the `evaluation_date`.
5. **Cyber Coverage Clause (`REVIEW_REQUIRED` / `RESUBMISSION_ALLOWED`):** Supplier must carry adequate cyber coverage *(illustrative ambiguous clause lacking threshold/certificate type)*.

## 3. Submitted Supplier Documents (Synthetic Plain-Text Excerpts)

- **`DOC-01` (`cert_of_incorp.txt`) — `COMPANY_REGISTRATION`:**
  - `Company Name: Acme Precision Components Ltd.`
  - `Registration Number: 10293847`
  - `Jurisdiction: United Kingdom`
- **`DOC-02` (`acme_bank_letter.txt`) — `BANK_VERIFICATION`:**
  - `Account Holder Name: Acme Trading Holdings Ltd.`
  - `Account Reference: ****4821`
- **`DOC-03` (`acme_coi.txt`) — `INSURANCE_CERTIFICATE`:**
  - `Insured: Acme Precision Components Ltd.`
  - `Public Liability Limit: GBP 5,000,000`
  - `Effective Date: 2025-12-15`
  - `Expiry Date: 2026-12-15`
- **Omitted Document:** No `TAX_CERTIFICATE` submitted.

## 4. Expected Outcome Under Deterministic Precedence

See [sample-output-packet.json](sample-output-packet.json) for the corresponding illustrative six-artifact output structure (`HUMAN_REVIEW_REQUIRED` under Precedence 2, overriding `ADDITIONAL_EVIDENCE_REQUIRED` for the missing tax certificate).
