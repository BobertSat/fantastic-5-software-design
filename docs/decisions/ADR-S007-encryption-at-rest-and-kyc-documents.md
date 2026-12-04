# ADR-S007: AES-256-GCM encryption at rest and KYC document storage

- **Status:** Proposed
- **Date:** 2026-12-04
- **Area / owner:** Identity & Security / member 1
- **Spec deviation:** Partly (the key lives in configuration, not an HSM; only selected fields are encrypted)

## Context

- Spec (`first-lab-assignment.pdf`) §3.4: "All confidential user data, transaction ledgers, and database backups must be encrypted using AES-256 standard encryption keys managed via dedicated hardware security modules (HSM)." Also GDPR.
- SCR-01A/B/C: "Doc: [ Upload ID / Passport ] (JPG/PDF)", "Passport Scan", "Erasmus Proof", "Certificate: registry_extract.pdf". Spec §11.1 lists "Register, KYC upload".
- Our commitments (`EuroGlobe Bank Implementation.pdf`): "Sensitive fields (personal codes, document numbers) encrypted with AES-256; passwords and PINs hashed. Keys stored in configuration instead of an HSM." and "No document upload processing, only file storage."
- ADR-S003, S004 left `personal_code`, `document_number` and `two_factor_secret` in plain text until this change.

## Decision

**Algorithm.** AES-256-GCM from .NET (`System.Security.Cryptography.AesGcm`): a fresh random 96-bit nonce per value and a 128-bit authentication tag, so a changed stored value fails to decrypt instead of returning garbage.

**What is encrypted:**

| Data | Where | Why |
|---|---|---|
| Personal code (customer or legal representative) | `identity.users.personal_code` | National identifier (GDPR special care) |
| Identity document number | `identity.kyc_records.document_number` | Identity document data |
| TOTP secret | `identity.users.two_factor_secret` | Whoever reads it can generate valid 2FA codes |
| Uploaded KYC files | `identity.kyc_documents.content` | Scans of passports and ID cards |

Passwords and card PINs stay **hashed** (one-way), as before. Account balances and ledgers belong to the Accounts module and aren't covered here (see Consequences).

**Format.** Text: `enc:v1:` + Base64(nonce | ciphertext | tag). Files: one version byte `0x01`, then nonce | ciphertext | tag, in a `bytea` column. The version allows a later algorithm or key change.

**Bound to its place.** The column name (and, for files, the document id) is passed as GCM associated data. An encrypted value copied into another column or another document's row fails to decrypt.

**Services do it explicitly.** Registration encrypts the personal code and document number, the 2FA setup encrypts the secret, and the 2FA check decrypts it. No EF value converters: they are built once per model, which doesn't fit a key from DI, and explicit calls make it obvious in review what is protected. The three columns are widened to `varchar(255)`.

**Old local data.** A value without the `enc:v1:` prefix was written before this change and is returned as it is, so existing local databases keep working. New writes are always encrypted.

**Key.** `Identity:Encryption:Key` = Base64 of 32 random bytes; a malformed key fails at startup.
- **Development, no key:** a fixed, public development key (derived from a constant string). Local data stays readable across restarts. It protects nothing and is documented as such.
- **Other environments, no key:** the app still starts (teammates' tests), but encrypting or decrypting fails with a message pointing here. Set it via the environment variable `Identity__Encryption__Key`.

**KYC documents** (`/api/users/me/documents`, signed-in user, any KYC status since files are uploaded during onboarding):

| Endpoint | Notes |
|---|---|
| `POST` (multipart: `kind`, `file`) | `kind`: `IdentityDocument`, `StudentCertificate`, `RegistryExtract`, `ProofOfAddress`. PDF, JPG or PNG only, **detected from the file's first bytes**, not the name or the client's content type. At most 5 MB. The name is reduced to a safe file name. SHA-256 of the original is kept. Audit: `KYC_DOCUMENT_UPLOADED`. |
| `GET` | The caller's documents (metadata), newest first. |
| `GET /{id}` | Downloads the decrypted file. Another user's document is 404, so ids don't reveal anything. |

As the proposal says, nothing reads the contents: the mocked KYC checks (ADR-S003) still decide on the form data.

## Alternatives considered

| Option | Why not |
|---|---|
| **HSM / cloud key vault** (spec §3.4) | Not available in this project; the proposal already says "keys stored in configuration". The key is read in one place, so swapping in a vault later is local. |
| **AES-CBC + HMAC** | Two primitives to combine correctly; GCM gives encryption and integrity in one. |
| **PostgreSQL `pgcrypto`** | The key would travel to the database with every query and appear in its logs. |
| **Whole-disk / database encryption only** | Protects stolen disks, not a leaked database dump or a curious database user. |
| **Files on disk or in object storage** | One more thing to back up and secure; files are small (5 MB), and the database already has backups and access control. |
| **Trust the file extension or content type** | Both come from the client; a renamed executable would pass. |

## Consequences

- Good:
  - A database dump no longer shows personal codes, document numbers, 2FA secrets or ID scans.
  - Tampering with an encrypted value, or moving it to another row, is detected.
- Bad / costs:
  - Encrypted columns can't be searched or indexed (nothing does that today).
  - No key rotation yet: changing the key makes old values unreadable. The `v1` prefix and version byte leave room for it.
  - The Development key is public; production must set its own.
  - Ledgers and balances (spec §3.4 "transaction ledgers") are member 2's data and not encrypted by this change.
- Follow-ups:
  - Key rotation (re-encrypt with a new key id).
  - If a frontend needs it: show which documents a user still has to upload per track.
