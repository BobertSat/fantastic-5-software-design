# ADR-M008: A fixed rate stays fixed for the whole term

- **Status:** Proposed
- **Date:** 2026-11-28
- **Area / owner:** Smart Mortgage calculation / member 3
- **Spec deviation:** Gap filled (the "5 yr" on SCR-08 is not modelled)

## Context

SCR-08 labels the fixed option "3.65 % locked (5 yr)", but the loan term is 25 years (300 months, SCR-06). The spec never says what happens after the fifth year. It could switch to variable, re-fix at a new rate, or something else. Neither Fig. 6 (Strategy) nor Fig. 8 (State) has a transition or event for the end of a fixed period, and there is no data field for it (Fig. 15 stores only `strategy_type`).

SCR-08's own totals point the other way: "Monthly: EUR 1,018 … Total: EUR 305k". 300 × €1,018 = €305,400, which is only true if the rate **never changes** in 25 years. Story 1 asks only to "compare and select between fixed and variable interest rates".

Modelling a reset after five years would need: a rule for the new rate, a scheduled job to apply it, customer notification, and a recalculation like the variable one. All of that would be invented, since the spec defines none of it.

## Decision

- `FixedRateStrategy` applies the configured fixed rate (`Mortgages:FixedAnnualRate`, default 3.65 %) **for the entire term**.
- A fixed-rate mortgage is never subscribed to Euribor updates. Its installment changes only through early repayment (Phase 10, "reduce payment").
- The "(5 yr)" on SCR-08 is treated as wireframe text without behaviour. The React screen (Phase 13) shows "fixed for the whole term".

## Alternatives considered

| Option | Why not |
|---|---|
| **Fixed for 5 years, then switch to variable** | Nothing in the spec defines it: no transition, data field or screen, and it contradicts SCR-08's 25-year total. It would also blur the fixed-vs-variable choice that Story 1 is about. |
| **Fixed for 5 years, then re-fix at the current fixed rate** | Same objections. It also needs a rate history for fixed rates that the spec doesn't have. |
| **Make the fixed period configurable** | Adds a whole feature (job, recalculation, notification) to satisfy two words on one screen. |

## Consequences

- Good:
  - Matches SCR-08's totals and the plain meaning of "fixed".
  - It keeps the fixed strategy trivial, and fixed and variable clearly different, which is what the Strategy pattern demonstrates.
- Bad / costs:
  - It deviates from the literal "(5 yr)" label.
  - Fixed-rate customers carry no rate risk for 25 years, which is less realistic for some markets than a reset.
- Follow-ups: none. This could be revisited only if the spec authors clarify the fixed period.
