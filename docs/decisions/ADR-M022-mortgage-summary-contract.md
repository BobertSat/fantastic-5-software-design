# ADR-M022: `IMortgageSummaryService`, the mortgage card for the SCR-05 dashboard

- **Status:** Proposed. The shape is open to member 5's review; it is the "ask member 5" item from our work split.
- **Date:** 2026-12-06
- **Area / owner:** Contracts / member 3 (implements it), member 5 (uses it on the dashboard)
- **Spec deviation:** Gap filled (SCR-05 shows a mortgage card, but no endpoint or interface provides it)

## Context

SCR-05 ("Active products at a glance") shows, for each mortgage:
- an id;
- the state ("[ ACTIVE ]");
- "Principal: EUR 185,420.00 | Rate: 4.15% (Var) | Next: EUR 942.10";
- a "View Details / Amortize Early" button, which leads to SCR-10.

Table 8.2 binds the button to `Mortgage.id, Mortgage.state`, and says it "Queries MortgageModule for amortization and status". The spec defines no interface for this. `Evaluation.pdf`, criterion 8: the dashboard has no endpoint.

Member 5's Dashboard module (ADR-D001) reads other modules only through `EuroGlobe.Contracts`. It lists "mortgage, leasing and vault sections once their owners add summary contracts" as a follow-up. Module isolation (ADR-M001) rules out reading our tables.

## Decision

- **`EuroGlobe.Contracts.Interfaces.IMortgageSummaryService.GetSummariesAsync(userId)`** returns `IReadOnlyList<MortgageSummary>`. It is implemented by `MortgageSummaryService` in the Mortgages module and registered by `AddMortgagesModule`.
- **`MortgageSummary`** is a plain record, like `InvestmentSummary` (ADR-D001):
  - id, state, rate type, annual rate;
  - original and remaining principal;
  - monthly payment, remaining term;
  - next due date, next installment amount;
  - overdue amount.
- **State and rate type are strings** (`"Active"`, `"Variable"`), so Contracts doesn't depend on the module's enums. The names are those of ADR-M006 and ADR-M002.
- **Which mortgages:** the open ones only.
  - Included: Approved (still to be signed), Active, Delinquent.
  - Left out: Rejected and Closed. They are history, available through `GET /api/mortgages`.
- **Order:** Delinquent first (needs action), then Active, then Approved; newest first within each.
- **"Next"** is the oldest unpaid installment. For a Delinquent mortgage that is the overdue one, the same one `POST /{id}/payments` pays first (ADR-M009).
- **One database query** (a projection with the next installment and the overdue sum), so the dashboard stays fast.
- If the module fails, the Dashboard's per-section guard (ADR-D001) hides only the mortgage card.
- **Wiring the card into `GET /api/dashboard` stays with member 5**: it's their module. The contract is ready for it.

## Alternatives considered

| Option | Why not |
|---|---|
| **The dashboard calls `GET /api/mortgages` over HTTP** | It's a module-to-module call through HTTP inside one process, and that list has no next installment or overdue amount. |
| **Return the module's `MortgageDetails` DTO** | Contracts would depend on the Mortgages project, which reverses the module dependency direction. |
| **Enums in Contracts for state and rate type** | They would duplicate the module's enums, and every new state would change Contracts. Strings with documented values are enough for a display card. |
| **Include Closed and Rejected mortgages** | SCR-05 shows "active products". Old ones would push the open ones out of a small card. |
| **Totals (sum of remaining principal) in the contract** | Easy for the dashboard to compute if it wants them. Keeping the contract minimal makes it easier to keep stable. |

## Consequences

- Good:
  - Member 5 can add the mortgage card without touching our code or database.
  - The values match the mortgage endpoints (tested against the same oracle numbers).
- Bad / costs:
  - One more contract to keep stable. Changing it needs member 5's agreement.
  - Strings for state and rate type aren't checked by the compiler on the dashboard side.
- Follow-ups: member 5 adds the `mortgages` section to `GET /api/dashboard`. The React SCR-05 card (Phase 13) can use either that or `GET /api/mortgages`.
