# ADR-L007: `ILeasingSummaryService`, the leasing card for the SCR-05 dashboard

- **Status:** Proposed. The shape is open to member 5's review.
- **Date:** 2026-12-10
- **Area / owner:** Contracts / member 4 (implements it), member 5 (uses it on the dashboard)
- **Spec deviation:** Gap filled (SCR-05 shows a leasing card, but no interface provides it)

## Context

SCR-05 shows "CAR LEASING (#LSG-4019) [ ACTIVE ] Audi Q4 e-tron | Monthly: EUR 429.00 | Next Due: 2026-11-28" and a "Manage Leasing Contract" button (Table 8.2: `LeasingContract.id`, leads to SCR-14). The Dashboard module reads other modules only through `EuroGlobe.Contracts` (ADR-D001, ADR-M001). It lists the leasing section as waiting for a summary contract.

## Decision

- `ILeasingSummaryService.GetSummariesAsync(userId)` returns `LeasingSummary(ContractId, VehicleModel, State, MonthlyFee, NextBillingDate)`, in the same style as `IMortgageSummaryService` (ADR-M022). `State` is a string, so Contracts doesn't depend on the module's enum.
- **Only Active contracts.** Drafts are left out: a Draft is an unsigned quote, it never expires and the customer can't discard it, so every abandoned quote would stay on the dashboard. Rejected and Closed contracts are history. All of them stay visible in `GET /api/leasing`.
- **Order:** next billing date first, so the next payment is on top.
- One query in the Leasing module. Registered by `AddLeasingModule`. Wiring it into `GET /api/dashboard` is member 5's.

## Alternatives considered

| Option | Why not |
|---|---|
| Include Drafts as "continue your quote" | They pile up with no way to remove them; the leasing pages list them instead. |
| The dashboard calls `GET /api/leasing` | An HTTP call between modules in one process, and that response has no vehicle model. |

## Consequences

- Good: member 5 can add the card without touching our code or tables.
- Bad / costs: one more contract to keep stable; changing it needs member 5's agreement.
