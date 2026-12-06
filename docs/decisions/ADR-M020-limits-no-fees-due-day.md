# ADR-M020: Amount and term limits, no fees, due day clamped to 28

- **Status:** Proposed
- **Date:** 2026-11-30
- **Area / owner:** Smart Mortgage product rules / member 3
- **Spec deviation:** Gap filled (the spec sets none of these)

## Context

The spec gives no minimum or maximum loan amount or term. Its example uses €200,000 over "25 Years (300 Mo)" (SCR-06), and SCR-06's dropdown implies a fixed set of terms. It mentions no origination fee, no early-repayment fee (SCR-10 shows only the interest saved), and no rule for the day of the month installments fall due (SCR-10 shows "Due: 2026-12-01"). Without limits, an application for €1 over 1 month, or €10 billion over 900 years, would be "valid". Without a due-day rule, a mortgage signed on 31 January has no clear due date in February.

## Decision

- **Limits:**
  - Amount: €10,000 to €2,000,000 (`MinAmount`, `MaxAmount`).
  - Term: 60 to 360 months, i.e. 5 to 30 years (`MinTermMonths`, `MaxTermMonths`).
  - Both inclusive and configurable in the `Mortgages` settings. Outside them, the quote and the application return **400** with the field named.
  - Startup refuses impossible settings (e.g. min > max, or terms above 600 months).
- **Money** inputs have at most 2 decimals (spec §9: "euros with two decimals").
- **No fees:** no origination fee and no early-repayment penalty. Early repayment applies the full amount to principal (ADR-M021).
- **Due day** (applied at signing; implemented in Phase 7, `RepaymentCalendar`):
  - The first installment falls due one month after signing.
  - The due day is the signing day-of-month **clamped to 28**, so every installment has the same day in every month, including February.
  - Example: signed on 30 November, the first due date is 28 December.

## Alternatives considered

| Option | Why not |
|---|---|
| **No limits** | Absurd inputs would reach the calculator and scoring. Banks always have product limits. |
| **Fixed list of terms** (e.g. 10/15/20/25/30 years, like a dropdown) | Stricter than needed. A range covers the dropdown and is simpler to validate. |
| **Fees as in real banks** | Unspecified amounts would be invented and would make totals harder to compare with the spec's examples. |
| **Due date on the same day, or the month's last day when shorter** (`AddMonths` behaviour) | Due dates would drift (31 → 28/29/30/31). A fixed day ≤ 28 keeps them identical every month, which is a common bank rule. |

## Consequences

- Good: inputs are bounded and validated consistently across the quote and the application. Totals are pure principal + interest. Due dates are predictable.
- Bad / costs: the limits are our invention. They are configurable, so the team or evaluators can change them without code changes. Customers signing on the 29th–31st get a first period a few days shorter than a month.
- Follow-ups: the due-day clamp is implemented and tested (Phase 7). "No early-repayment fee" is implemented in Phase 10 (ADR-M021).
