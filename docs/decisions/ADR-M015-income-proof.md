# ADR-M015: Proof of income is a required document reference plus explicit consent

- **Status:** Proposed
- **Date:** 2026-11-30
- **Area / owner:** Smart Mortgage application / member 3
- **Spec deviation:** Gap filled (no upload, storage or verification is specified)

## Context

Story 1: "The applicant must upload verified proof of income documentation and explicitly consent to automated credit agency background checks." SCR-06 shows "Proof Income: [ bank_statement.pdf OK ]".

The spec defines no upload endpoint, file store, size or format limits, or verification process. Our evaluation lists "KYC document upload" among the missing endpoints (`Evaluation.pdf`, criterion 8). Our commitments say: "No document upload processing, only file storage" (for registration documents).

## Decision

- The application carries `incomeProofDocumentRef`: a **required** string of at most 500 characters. It identifies the uploaded document, e.g. a file name, a storage key or a URL.
- The reference is **stored as given** on the mortgage (`income_proof_document_ref`) and is **not verified**, opened or parsed.
- `creditCheckConsent` must be **`true`**, otherwise 400. The consent is stored on the mortgage, so it is auditable. Only after consent is the credit bureau queried (ADR-M014).
- When the team adds a shared document upload (likely with KYC documents, member 1), the field will hold that service's document id. The API shape doesn't change.

## Alternatives considered

| Option | Why not |
|---|---|
| **Multipart upload in the mortgage endpoint** | It duplicates file handling that belongs with KYC documents, and needs storage, virus scanning and limits the spec doesn't define. |
| **Verify the document (OCR, matching income)** | Out of scope and not specified. Our commitments mock external checks. |
| **Make proof optional** | Story 1 says "must". |

## Consequences

- Good: Story 1's requirement is represented and enforced; no file handling in the mortgage module; ready for a shared document service.
- Bad / costs: the "verified" in "verified proof of income" is not implemented. Any non-empty reference is accepted. The demo should say so.
