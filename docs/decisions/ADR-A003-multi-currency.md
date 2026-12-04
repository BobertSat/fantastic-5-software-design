# ADR-A003: Multi-currency accounts without currency conversion

- **Status:** Proposed
- **Date:** 2026-12-04
- **Area / owner:** Accounts, Payments / member 2
- **Spec deviation:** Gap filled (the spec promises multi-currency accounts but defines no FX rules)

## Context

- Spec (`first-lab-assignment.pdf`) §2.1 Must #2: "Multi-Currency Basic Accounts and Instant Transfers". §9 says "Currency is EUR by default"; SCR-05 shows an EUR/USD rate but no conversion rules.
- Our evaluation (`Evaluation.pdf`, criterion 2): "Must #2 asks for multi-currency accounts and SEPA Instant, but the API says EUR only, and no FX rules or SEPA behaviour are defined."
- Our commitment (`EuroGlobe Bank Implementation.pdf`): multi-currency accounts "fully implemented as in the documentation", and card payments "rounded up to the next whole euro".

## Decision

- Accounts can be opened in **EUR, USD or GBP** (`AccountManagementService.SupportedCurrencies`); anything else is 400 `VALIDATION_FAILED`.
- **No conversion:** a transfer must be in the source account's currency, and an internal transfer only goes to an account in the same currency (422 otherwise).
- **SEPA is EUR only** (ADR-A004).
- **Round-ups only for EUR card payments** for now (Robert, 2026-12-04).
- Totals are shown **per currency** (`GET /api/accounts/balance`, ADR-A005), never summed across currencies.
- Other modules that need euros (mortgages, leasing) check the account's currency themselves.

## Alternatives considered

| Option | Why not |
|---|---|
| EUR only | Breaks the multi-currency promise (Must #2). |
| Conversion with configurable fixed rates | More code and rules (rate source, rounding, both amounts in the ledger) that the spec doesn't define; can be added later as a transfer-chain handler. |

## Consequences

- Good: simple and predictable; no rounding or rate questions.
- Bad / costs: a user can't move money between their EUR and USD accounts.
- Follow-ups: optional FX conversion (plan item 4.3b).
