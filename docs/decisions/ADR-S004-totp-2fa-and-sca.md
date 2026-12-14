# ADR-S004: TOTP two-factor authentication, onboarding verification and the real SCA check

- **Status:** Proposed
- **Date:** 2026-12-03. **Updated 2026-12-09:** a `Pending` user needs the KYC documents of their track before the confirm step verifies them (review of #64).
- **Area / owner:** Identity & Security / member 1
- **Spec deviation:** Partly (the spec contradicts itself on 2FA; we follow our proposal)

## Context

- Spec (`first-lab-assignment.pdf`):
  - §3.4: "Mandatory 2FA enforcement using time-based one-time passwords (TOTP) or hardware keys for high-risk operations including fund transfers and credential alterations" and "Full compliance with PSD2 SCA".
  - SCR-02: "Scan QR Code with Authenticator App", "Setup Key", "6-Digit Code", "[X] Enable Biometrics", "[ Verify & Finish Onboarding ]".
  - Table 8.1, SCR-02: binds `User.two_factor_secret` and `kyc_status='VERIFIED'`; "Validates RFC 6238 TOTP; initializes primary Account."
  - §11.2 and §11.4 drop it again: "no 2FA needed", "API prototype allows simple token auth".
- Our commitments (`EuroGlobe Bank Implementation.pdf`): "Implemented with TOTP (authenticator app), as shown in the wireframes, for login and high-risk actions (transfers, vault approvals, contract signing). Hardware keys and biometrics will not be supported." The team agreed the proposal is the final scope.
- `IScaService.VerifyTotpAsync(userId, code)` is already used by Accounts (transfers), Leasing and Vaults. Until now it was `MockScaService` in the Accounts module, which accepts any 6 digits.

## Decision

**Algorithm.** RFC 6238 TOTP with the defaults every authenticator app supports: HMAC-SHA1, 30-second steps, 6 digits, a 160-bit random secret stored as Base32. A code from one step before or after the current one is also accepted (clock drift, slow typing). Implemented in `Totp` (about 60 lines) and tested against the RFC 6238 and RFC 4648 test vectors, so no extra package is needed. Codes are compared in constant time.

**One code, one use.** The step of the last accepted code is stored (`two_factor_last_used_step`). A code from that step or an older one is refused, so a code seen over someone's shoulder can't be replayed (RFC 6238 §5.2). The user row has an optimistic concurrency token (PostgreSQL `xmin`), so two requests can't both use the same code at the same moment.

**Setup (SCR-02), signed in:**

| Endpoint | Result |
|---|---|
| `POST /api/auth/2fa/setup` | 200 `{ setupKey, otpAuthUri }`. A new secret replaces an unconfirmed one. The client draws `otpAuthUri` as the QR code; `setupKey` (groups of four) is for typing in by hand. 409 `TWO_FACTOR_ALREADY_ENABLED` if already on. |
| `POST /api/auth/2fa/confirm { code }` | 200 `{ twoFactorEnabled: true, kycStatus }`. 2FA is on from now on. Wrong, expired or reused code: 422 `INVALID_TWO_FACTOR_CODE`. No setup yet: 409 `TWO_FACTOR_SETUP_NOT_STARTED`. A `Pending` user without the documents of their track: 422 `KYC_DOCUMENTS_MISSING`. |

**Finishing onboarding.** Confirming makes a `Pending` user **`Verified`** (Table 8.1), which is the moment `IKycStatusService` starts returning true. A `Rejected` user can turn 2FA on but stays `Rejected`. On verification the module publishes **`UserVerified(UserId, Email, VerifiedAt)`** (new in `EuroGlobe.Contracts.Events`) and writes `TWO_FACTOR_ENABLED` and `KYC_VERIFIED` audit entries.

**Documents before verification (added 2026-12-09).** SCR-01A/B/C ask for an upload on every track, and Table 8.1 verifies the user on SCR-02, the step after it. Becoming `Verified` also opens the primary EUR account (`UserVerified`). So the server, not only the web app's document step, refuses to verify a `Pending` user who hasn't uploaded what their track needs (`KycDocumentRequirements`):

| Track | Required (`KycDocumentKind`) | Optional |
|---|---|---|
| Local (SCR-01A "Upload ID / Passport") | `IdentityDocument` | |
| Foreign (SCR-01B "Passport Scan", "Erasmus Proof") | `IdentityDocument` | `StudentCertificate` |
| Business (SCR-01C "registry_extract.pdf") | `RegistryExtract` | |

The check runs **before** the code is checked, so a user sent back to the upload step keeps their code. `Rejected` users aren't checked, because they never become Verified. Before this, typing `/setup-2fa` in the address bar skipped the upload and still gave a verified user with an account (found in the review of #64).

**Login.** Once 2FA is on, `POST /api/auth/login` also needs `totpCode`. Missing: 401 `TWO_FACTOR_REQUIRED` (the client then shows the code field and sends the request again). Wrong or reused: 401 `INVALID_TWO_FACTOR_CODE` and a `LOGIN_FAILED` audit entry. The password is still checked first, so a wrong password always gives `INVALID_CREDENTIALS`.

**SCA for other modules.** `TotpScaService` is now the `IScaService`. It returns true only for a user with 2FA on and a fresh, correct code, and marks that code as used. `AddIdentityModule()` removes the Accounts mock registration and adds this one **when a database is configured**. Without a database the real check can't work, so the mock stays: teammates' in-memory API tests (e.g. the Accounts endpoint tests, which run without `ConnectionStrings:EuroGlobe`) keep working. Tests that want a fake still register their own in `ConfigureTestServices`, which runs later and wins; the Leasing and Vaults API tests already do this.

**Time.** Codes use the real clock (`TimeProvider`), not `IClock`, like the login token (ADR-S002): a simulated clock must never change which code is valid.

## Alternatives considered

| Option | Why not |
|---|---|
| **A TOTP package (e.g. Otp.NET)** | The algorithm is short and fully specified with official test vectors; a dependency would hide the part reviewers and the defence will ask about. |
| **Two-step login (password gives a temporary token, then the code)** | More endpoints and another token type. Sending the code with the same request is simpler for the React client and the `.http` file. |
| **Make the user Verified when the KYC checks pass** | Contradicts Table 8.1, where only SCR-02 sets VERIFIED. |
| **Open the primary account directly from Identity** | `IAccountService` has no "open account" method, and calling Accounts' internals would couple the modules. An event lets member 2 react when ready. |
| **Keep the mock as the default `IScaService`** | Every "high-risk" action would accept 123456, so the 2FA from the proposal would exist only on paper. |
| **Biometrics / hardware keys** (SCR-02, §3.4) | Explicitly out of scope in our proposal. |
| **Enforce the upload only in the web app** | The API is the boundary: anyone with a login token can call `/api/auth/2fa/confirm` directly and get an account without KYC documents. |
| **Check the documents in `POST /2fa/setup` instead** | Confirm is the step that verifies the user; a check at setup could be skipped by a setup started before the documents were deleted or changed. |

## Consequences

- Good:
  - Transfers, leasing approval and vault approvals now need a real code from the user's authenticator app.
  - Users become `Verified` through the flow the spec draws, so other modules can switch their KYC placeholders to `IKycStatusService`.
  - Easy to demo with any phone authenticator app.
- Bad / costs:
  - A teammate's manual API testing now needs a user with 2FA set up (or a fake `IScaService` in their tests, as the Leasing and Vaults tests already have).
  - No way yet to reset 2FA for a user who loses their phone.
  - Every end-to-end test and demo that onboards a user must upload a document first (Accounts, Investments and Mortgages tests, `Identity.http`).
  - The secret is stored as plain text until the AES-256 encryption PR.
- Follow-ups:
  - Accounts (member 2): subscribe to `UserVerified` to open the primary account; `MockScaService` can be deleted or kept only for tests.
  - Encrypt `two_factor_secret` (AES-256 PR).
