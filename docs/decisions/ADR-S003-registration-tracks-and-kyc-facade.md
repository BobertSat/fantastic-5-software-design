# ADR-S003: Registration tracks, KYC Facade with mocked providers, and the user data model

- **Status:** Proposed
- **Date:** 2026-12-03
- **Area / owner:** Identity & Security / member 1
- **Spec deviation:** Yes (data model and status names), plus gaps filled

## Context

- Spec (`first-lab-assignment.pdf`):
  - §2.1 Must 1: registration for local citizens, international residents (e.g. Erasmus students) and SMEs "with automated KYC/AML checks".
  - SCR-01A/B/C and Table 8.1: three forms. Each leaves the user `kyc_status='PENDING'`. SCR-01A "Validates LT ID checksum and initiates automated AML check", SCR-01B "Verifies international passport and academic certificate", SCR-01C "Queries State Registers database for legal representative". SCR-02 (2FA) sets `kyc_status='VERIFIED'`.
  - §9.3: `POST /api/users/register { legal_type, full_name, email, password, country, kyc: { document_type, document_number, consent } }` → `201 { user_id, status: "pending_kyc" }`.
  - §11.1: "Registration and KYC: Facade … User, KycRecord".
  - Fig. 15 `User`: `id UUID, legal_type VARCHAR(16), kyc_status VARCHAR(16), personal_code VARCHAR(32)`.
- `euroglobe.sql` `users`: `id INT, email, password_hash, first_name, last_name, created_at`.
- Our commitments (`EuroGlobe Bank Implementation.pdf`): "KYC/AML and State Registers will be mocked (auto-approve, with a configurable reject rule). No document upload processing, only file storage."
- Our evaluation: registration has no flow, no acceptance criteria, and the SQL contradicts Fig. 15.

## Decision

**Request.** `POST /api/users/register` takes the spec's fields in camelCase (ADR-M002), plus one block per track. Exactly one block must be sent, matching `legalType`:

| Track | Block | Required | Allowed documents |
|---|---|---|---|
| `Local` (SCR-01A) | `local` | `personalCode` (valid Lithuanian code: 11 digits, real birth date, checksum) | `IdCard`, `Passport` |
| `Foreign` (SCR-01B) | `foreign` | `nationality`, `status` (`ErasmusStudent` / `Resident`), `taxCountry`; `university` for students | `Passport`, `ResidencePermit` |
| `Business` (SCR-01C) | `business` | `companyName`, `registrationCode` (9 digits), `representativePersonalCode`; optional `vatNumber` (LT + 9 or 12 digits), `industryCode` | `RegistryExtract` |

Common rules: `fullName` 2-200 characters (for a business, the representative), valid `email` (stored lower-case, unique), `password` 8-128 characters with a letter and a digit, 2-letter `country`, `kyc.consent` must be `true`. All errors come back at once as 400 `VALIDATION_FAILED` (ADR-M018). A duplicate email is 409 `EMAIL_TAKEN`.

**KYC checks: Facade pattern.** `KycFacade.CheckAsync` is the single entry point. It always calls the document verifier and AML screening, and for a business also the State Registers. Each provider is an interface with a mock that approves everyone except what `Identity:Kyc` lists:

| Setting | Rejection reason |
|---|---|
| `RejectedDocumentNumbers` | `DOCUMENT_NOT_VERIFIED` |
| `SanctionedNames` | `AML_SANCTIONS_MATCH` |
| `HighRiskCountries` | `AML_HIGH_RISK_COUNTRY` |
| `UnknownCompanyCodes` (business only) | `COMPANY_NOT_IN_STATE_REGISTER` |

**Status.** `Pending` → `Verified` / `Rejected`.
- Checks pass → `Pending`: the spec's next step is the 2FA setup (SCR-02), which makes the user `Verified` (next PR).
- Any check fails → `Rejected`, with every reason.
- Either way the response is **201** `{ userId, kycStatus, rejectionReasons }`, and a `USER_REGISTERED` (plus `KYC_REJECTED`) audit entry is written. A rejected user is still stored, because KYC/AML decisions must be kept, and can log in to see the status, but `IKycStatusService` reports them as not verified, so every gated action returns 422 (§11.1).

**Data model** (`identity` schema, ADR-M001):

| Spec / SQL | Ours | Why |
|---|---|---|
| SQL `id INT`, Fig. 15 `UUID` | `uuid` (UUIDv7) | ADR-M003 |
| SQL `first_name`, `last_name` | `full_name` | The API and every screen use one "Full Name" field. |
| SQL has no `legal_type`, `kyc_status`, `personal_code` | from Fig. 15, same lengths | Needed by the tracks and the KYC gate. |
| Fig. 15 `kyc_status` values `PENDING`/`VERIFIED`; API `pending_kyc` | `Pending` / `Verified` / `Rejected` | Enum names (ADR-M002); the spec has no rejected state at all. |
| not in either | `country`, `phone`, `address` | From the screens and the API's `country`. |
| §11.1 names `KycRecord`, no fields | `kyc_records`: document type and number, `details` (jsonb, the track block), `passed`, `rejection_reasons`, `consent_given_at`, `checked_at` | One row per check run; the track-specific fields differ too much for columns. |

**Not in this decision:**
- Document file upload (next PR, with 2FA). The request carries the document type and number only.
- AES-256 encryption of `personal_code` and `document_number` (spec §3.4; planned PR). Until then they are stored as plain text, in the dev database only.

## Alternatives considered

| Option | Why not |
|---|---|
| **One flat request with every field optional** | It hides which fields belong to which track, and the validation becomes a maze of conditions. |
| **Return 422 and store nothing when KYC fails** | Loses the record of a failed AML check, and the user could just retry with other data. |
| **Mark the user Verified as soon as the checks pass** | Contradicts Table 8.1, where only SCR-02 sets VERIFIED. |
| **Columns for every track field** | Most would be empty for two of the three tracks, and nothing queries them. |
| **Accept the spec's sample personal code `39405120000`** | Its checksum is wrong (the right last digit is 1), and the spec itself requires the checksum check. Our `.http` and test samples use valid codes. |

## Consequences

- Good:
  - All three tracks from the screens work through one endpoint, with the Facade the spec asks for.
  - Testers can trigger every rejection reason through configuration, without code changes.
- Bad / costs:
  - Until 2FA lands, nobody becomes `Verified`. Modules that switch to `IKycStatusService` before then will return 422 for everyone, so they should switch after the 2FA PR (or keep their placeholder until then).
- Follow-ups:
  - 2FA setup (SCR-02) → `Verified`; document upload.
  - AES-256 for sensitive fields.
