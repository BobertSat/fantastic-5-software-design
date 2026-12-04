# ADR-A004: Transfers as a Chain of Responsibility; SEPA is instant and EUR only

- **Status:** Proposed
- **Date:** 2026-11-30
- **Area / owner:** Accounts / member 2
- **Spec deviation:** Gap filled (the spec defines no transfer flow or SEPA behaviour)

## Context

- Spec (`first-lab-assignment.pdf`):
  - §2.1 Must #2: "Multi-Currency Basic Accounts and Instant Transfers … SEPA Instant processing".
  - §9.3: `POST /api/accounts/{id}/transfers`, errors 400 / 403 / 422.
  - §10 assigns Chain of Responsibility to transfers, but §6.7 only describes it for vault withdrawals.
- Our evaluation (`Evaluation.pdf`): "no FX rules or SEPA behaviour are defined", "There are no flows for … transfers", and "Traceability assigns Chain of Responsibility to transfers … but section 6 describes none of these".
- Our commitment (`EuroGlobe Bank Implementation.pdf`): multi-currency accounts and instant transfers "fully implemented as in the documentation".

## Decision

- A transfer runs through `TransferPipeline`, a Chain of Responsibility. Each handler checks one rule and stops the chain on failure:
  1. `RequestValidationHandler`: amount > 0 with 2 decimals, 3-letter currency, valid IBAN, TOTP present, not the same account (400).
  2. `AccountStatusHandler`: source account active (409) and in the transfer currency (422).
  3. `RecipientResolverHandler`: an IBAN of a EuroGlobe account means an internal transfer (target must be active and in the same currency, 422); any other IBAN means SEPA, which is **EUR only** (422).
  4. `BalanceHandler`: enough available balance (422).
  5. `ScaHandler`: TOTP valid (403).
  6. `ExecuteTransferHandler`: moves the money, writes both ledger entries and audit entries.
- "Instant" means the transfer completes or fails within the request. Internal transfers credit the target directly. External ones go to `ISepaGateway` (`MockSepaGateway`, with a configurable reject rule); if it rejects, the debit is reversed and the request fails with 422.
- No amount limit. SEPA Instant's former €100,000 cap was removed in October 2025 under the EU Instant Payments Regulation.

## Alternatives considered

| Option | Why not |
|---|---|
| All checks in one `TransferAsync` method | One long method that every new rule edits. The handlers can each be tested on their own, and §10 asks for this pattern. |
| SEPA in any currency | SEPA only moves euros. A USD account can still send USD to another EuroGlobe USD account. |
| Asynchronous SEPA with a "pending" status | §9.3 returns `"status": "completed"` immediately, and "instant" means no waiting state. |

## Consequences

- Good: each rule is one small, separately tested class, and adding a rule means adding a handler.
- Bad / costs: cross-currency transfers are not possible (see the multi-currency decision, plan item 4.3).
- Follow-ups: an ownership check (403, "not your account") becomes the first handler once a shared current-user contract exists.
