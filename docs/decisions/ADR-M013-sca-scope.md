# ADR-M013: TOTP (SCA) only for signing and early repayment

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Smart Mortgage security / member 3 (SCA itself: member 1, ADR-S004)
- **Spec deviation:** Yes. The spec's §11.2 removes 2FA/SCA; we keep it where money and contracts are at stake.

## Context

The spec is self-contradictory on strong customer authentication:
- **§3.4 requires** "Mandatory 2FA … using TOTP … for high-risk operations including fund transfers" and PSD2 SCA.
- **Fig. 1** has `signContract(SCA)` and "Verify digital signature". **SCR-09** has "Digital SCA Signature: Enter SCA Code".
- But **§11.2** says "2FA/SCA: Removed for academic scope", and §11.4 says "API prototype allows simple token auth".

Our commitments (`EuroGlobe Bank Implementation.pdf`) restore it: "2FA / SCA: Implemented with TOTP (authenticator app) … for login and high-risk actions (transfers, vault approvals, contract signing)." Member 1 provides `IScaService.VerifyTotpAsync` (ADR-S004). That check is one-time: a code is consumed once accepted.

A mortgage has several actions with very different risk:
- applying, which only creates a record and runs scoring,
- choosing a rate, which is reversible until signing,
- **signing**, which creates a binding contract and pays out up to €2,000,000,
- **early repayment**, which takes money out of the account (SCR-10),
- paying overdue installments, which settles debt the customer already owes.

## Decision

- **SCA required:**
  - **Signing:** `POST /{id}/sign { totpCode }` (SCR-09).
  - **Early repayment:** `POST /{id}/amortize { …, totpCode }` (SCR-10, ADR-M021). The preview needs no code.
- **No SCA:**
  - applying,
  - the quote,
  - choosing or changing the rate,
  - all reads,
  - **paying overdue installments** (`POST /{id}/payments`, Phase 9). It only settles what is already due and returns the mortgage to Active. Asking for a code there makes a late payer's way back harder without protecting anything.
- **Order of checks when signing:**
  1. the request fields (400),
  2. ownership (403/404),
  3. state and "a rate is chosen" (409),
  4. **then** the code. A failed code gives **422 `SCA_FAILED`** and changes nothing.

  Because the state check comes first, the customer isn't asked to spend a code on an action that can't succeed.
- **The code is never stored or logged** by the mortgage module. It goes only to `IScaService`.
- **Consequence of one-time codes:** if signing then fails for another reason (e.g. the account can't receive the money, 422), the code is used up and the customer enters the next one.

## Alternatives considered

| Option | Why not |
|---|---|
| **No SCA (spec §11.2)** | It contradicts §3.4, Fig. 1, SCR-09 and our commitment. Signing a loan is the highest-risk action in the module. |
| **SCA on every write** (apply, rate, pay overdue) | Friction without benefit: those actions don't create obligations or move money out on the customer's initiative. Paying arrears should be as easy as possible. |
| **Check the code before the state** | A customer could burn a one-time code on a request that then fails with 409. |

## Consequences

- Good:
  - The binding and money-moving actions are protected, as PSD2 intends.
  - Reversible or debt-settling actions stay simple.
  - One shared implementation (member 1), so codes behave the same as for transfers and vault approvals.
- Bad / costs:
  - It deviates from the spec's §11.2 simplification.
  - Demos need a 2FA-enabled user and an authenticator. In tests and without a database, a fake or mock `IScaService` is used.
