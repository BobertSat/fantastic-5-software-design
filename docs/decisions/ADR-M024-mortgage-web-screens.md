# ADR-M024: Mortgage web screens: one page per mortgage that follows its state, and a rejection screen (SCR-07B)

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Web frontend, Smart Mortgage screens / member 3 (frontend conventions: ADR-F001)
- **Spec deviation:** Yes. SCR-07B is added, and SCR-07 to SCR-10 are combined into one page per mortgage instead of separate screens.

## Context

The spec draws SCR-06 (application form), SCR-07 (scoring), SCR-08 (rate comparison), SCR-09 (signing) and SCR-10 (active mortgage) as separate screens, plus a mortgage card on SCR-05.
- It has no screen for a declined application: SCR-07 only shows the happy path.
- SCR-10 binds to the non-existent `Amortization(applied_to)` (ADR-M021).
- `Evaluation.pdf`, criterion 9: the UI flows don't say what happens on errors or in the other states of Fig. 8.

The frontend conventions are fixed by ADR-F001: React + TypeScript + Vite, the public API only, a `sessionStorage` token, and Vitest with a 70 % gate.

## Decision

- **Routes:**
  - `/mortgages` lists the customer's mortgages.
  - `/mortgages/apply` is SCR-06.
  - `/mortgages/:id` shows **the step the mortgage's state allows** (State pattern, Fig. 8):
    - Approved: SCR-07's checks, SCR-08's two rates and, once a rate is chosen, SCR-09's signing;
    - Rejected: **SCR-07B**;
    - Active, Delinquent or Closed: SCR-10.

  A bookmark or a reload always lands on the right step, and the page can't offer an action the API would refuse with 409.
- **SCR-06 live estimate:**
  - while the customer types, the quote endpoint (debounced 300 ms) gives both installments;
  - the page shows LTV and DTI against the 85 % and 35 % limits, with the DTI using the higher installment like the scoring does (ADR-M005);
  - the loan amount is computed as price − down payment, so the "amount + down payment = price" error can't happen.
- **SCR-07B (new):** the rejection reasons, the checks table, and advice that depends on which check failed (DTI: borrow less or for longer; LTV: a larger down payment; credit score: check the report). It also says that nothing was signed or paid, and links to applying again.
- **SCR-10:**
  - balance, installment, rate and remaining term;
  - when Delinquent, a "Payment overdue" panel with one button that pays everything due (no code, ADR-M013);
  - when Active, early repayment: amount → both options with the new payment, term, last date and interest saved → confirm with a code (ADR-M021). When ReducePayment isn't possible, the page explains why;
  - the schedule (first 12 rows, then "Show all") and the history.
- **SCR-05 card:** a `MortgageCard` on the dashboard reads `GET /api/mortgages` itself, so a mortgage failure only blanks the card (like ADR-D001's sections). It shows "Principal | Rate (Var) | Next" as in the wireframe. `annualRate` was added to the list response for this.
- **Code layout:**
  - mortgage API calls and types are in `src/api/mortgages.ts` and the screens in `src/pages/mortgages/`, not in the shared `types.ts`/`endpoints.ts`, so they don't conflict with other modules' changes;
  - the shared files touched are one line each: the routes in `App.tsx`, the nav link in `Layout.tsx`, the card in `DashboardPage.tsx`, and styles appended to `styles.css`.
- **Texts are for customers:** no ADR numbers or error codes on screen. Errors with a known `code` (SCA_FAILED, INSUFFICIENT_FUNDS, KYC_NOT_VERIFIED) get a specific message; any other error shows the API's own message.

## Alternatives considered

| Option | Why not |
|---|---|
| **One route per spec screen** (`/mortgages/:id/scoring`, `/rate`, `/sign`, …) | Every route would need guards for states where it makes no sense, and a stale tab could offer signing for an Active mortgage. |
| **A multi-step wizard holding the state in the browser** | The real state is on the server (auto-approval, signing, the daily job). A reload would lose the wizard. |
| **Compute the estimate in the browser** | It would duplicate the decimal annuity math, which can drift by a cent; the quote endpoint exists for this (Story 1). |
| **Wire the card into `GET /api/dashboard`** | That's member 5's endpoint. The card works today with the mortgage API and can switch to `IMortgageSummaryService` (ADR-M022) once member 5 adds it. |

## Consequences

- Good:
  - The whole Fig. 8 lifecycle can be shown in the browser.
  - The amounts are the API's, the same values the backend tests check against the Python oracle.
  - 45 component tests; frontend coverage is 99 % of lines and 95 % of branches.
- Bad / costs:
  - The page fetches the mortgage, its history and its schedule separately (three small calls).
  - The SCR-05 card makes its own call next to `GET /api/dashboard`.
