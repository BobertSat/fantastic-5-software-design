# ADR-M019: Mortgage endpoints added beyond the spec (running list)

- **Status:** Proposed. **Living document:** each phase that adds an endpoint adds a row here, and the list is final in Phase 11.
- **Date:** 2026-11-30 (last updated in Phase 10, 2026-12-06)
- **Area / owner:** Smart Mortgage API / member 3
- **Spec deviation:** Yes (additions)

## Context

The spec's API (§9.2) has three mortgage endpoints:
- `POST /api/mortgages`,
- `POST /api/mortgages/{id}/rate-decision`,
- `POST /api/mortgages/{id}/amortize`.

Its screens need more:
- SCR-07 shows the scoring,
- SCR-08 compares the offers before any mortgage exists,
- SCR-10 shows the schedule and state,
- SCR-05 lists the customer's mortgages.

Fig. 8's lifecycle also needs signing, repayments and termination. `Evaluation.pdf`, criterion 8: "Many use cases have no endpoint: … mortgage status …" and "covers about half of the screens and use cases".

## Decision

Add the endpoints below. All require a signed-in user and act only on that user's own mortgages (403 otherwise). Errors follow ADR-M018.

| Endpoint | Why | Screen | Added in |
|---|---|---|---|
| `POST /api/mortgages/quote` | Compare fixed vs variable before applying (Story 1). Nothing stored. | SCR-06, SCR-08 | Phase 5 |
| `GET /api/mortgages` | List my mortgages | SCR-05 card, SCR-10 | Phase 6 |
| `GET /api/mortgages/{id}` | State, terms, balances | SCR-07 to SCR-10 | Phase 6 |
| `GET /api/mortgages/{id}/scoring` | The automated scoring report | SCR-07 / SCR-07B | Phase 6 |
| `GET /api/mortgages/{id}/history` | Every state change: who, when, why (audit trail) | SCR-10, support | Phase 6 |
| `POST /api/mortgages/{id}/sign` | Sign with the TOTP code; activates, stores the schedule and pays out (ADR-M013, M016) | SCR-09 | Phase 7 |
| `GET /api/mortgages/{id}/schedule` | The amortization schedule | SCR-10 | Phase 7 |
| `GET` / `PUT /api/admin/euribor` (admin, ADR-J006) | Read / set Euribor; setting it recalculates variable mortgages (ADR-M011) | demo | Phase 8 |
| `POST /api/mortgages/{id}/payments` | Pay everything due so far, no TOTP (ADR-M009, M013) | SCR-10 | Phase 9 |
| `POST /api/admin/mortgages/{id}/terminate` (admin, ADR-J006) | End a Delinquent mortgage (ADR-M010) | demo | Phase 9 |
| `GET /api/mortgages/{id}/amortize/preview?amount=` | Both early repayment options before committing, nothing changed (ADR-M021) | SCR-10 | Phase 10 |

The spec's own three endpoints keep their paths. Their bodies are adjusted:
- `POST /api/mortgages`: ADR-M007.
- `POST /{id}/rate-decision`: body `{ "rateType": "Fixed" | "Variable" }` instead of `{ "rate_type": "fixed" }`. The response is `200` with `rateType`, `annualRate`, `euribor`/`margin` (variable only), `monthlyPayment`, `totalInterest`, `totalCost` and `state`, instead of `{ "status": "rate_selected", "monthly_payment" }`. Approved only (409 otherwise); choosing again replaces the choice (ADR-M006).
- `POST /{id}/amortize`: body `{ "amount", "mode": "ReduceTerm" | "ReducePayment", "totpCode" }` instead of an amount alone. The response is `200` with the new installment, remaining term, last due date, interest saved and state (ADR-M021, M013).

## Alternatives considered

| Option | Why not |
|---|---|
| **Only the spec's three endpoints** | SCR-07, SCR-08 and SCR-10 couldn't show their data, and signing or repaying would be impossible. |
| **One "do everything" endpoint per mortgage** (e.g. `PATCH` with an action field) | It hides the lifecycle operations, and each operation needs its own validation, SCA and errors. |
| **Return everything from one GET** (schedule, history and scoring in the details) | Large responses for the dashboard list. Separate reads match the separate screens. |

## Consequences

- Good:
  - Every mortgage screen has an endpoint.
  - The API is the full lifecycle, testable through `Mortgages.http`.
- Bad / costs:
  - The API surface is larger than the spec's, which this ADR documents.
  - Ownership must be checked on every endpoint; tests cover 403 and 404 for each read.
