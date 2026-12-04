# ADR-M004: Annuity formula, rounding and default rates

- **Status:** Proposed
- **Date:** 2026-11-28
- **Area / owner:** Smart Mortgage calculation / member 3
- **Spec deviation:** Gap filled. The spec gives no formula, and its example numbers are corrected here.

## Context

The spec names the Strategy pattern for fixed and variable interest (§6.1, Fig. 6) and shows example numbers. It never says **how** an installment is calculated. Our evaluation states: "There is no formula for mortgage payments … The example numbers disagree" (`Evaluation.pdf`, criterion 3).

For the same loan, €200,000 over 300 months (SCR-06 to SCR-10), the spec's numbers can't come from one formula:

| Spec says | Rate it shows | Rate that installment actually needs (our check) |
|---|---|---|
| SCR-08 fixed: €1,018 / month, total €305k | 3.65 % | ≈ 3.66 %, consistent |
| SCR-08 variable: €942 / month, total €282k | "Euribor + 1.4 %" | ≈ 2.94 % |
| SCR-05/09/10 variable: €942.10 / month | 4.15 % | ≈ 2.94 %, not 4.15 % |
| §9.3 API example: `monthly_payment: 1043.17` | (fixed) | ≈ 3.89 %, neither option |

At 4.15 %, the correct installment is **€1,072.31**. The variable option is therefore *more* expensive than the fixed one, the opposite of what SCR-08 suggests. The spec gives no Euribor value either. "Euribor + 1.4 %" = 4.15 % implies Euribor = 2.75 %.

## Decision

- **Standard annuity**, the usual formula for EU residential mortgages:
  `M = P · r / (1 − (1 + r)^−n)`, where `r = annual rate / 12` and `n` = months. If `r = 0`, then `M = P / n`.
- **All money math in `decimal`.** `(1 + r)^n` is computed by repeated multiplication, never `Math.Pow`, which goes through `double` and can lose cents. The only `double` use is estimating a month count for early repayment (reduce term), and that estimate is then verified in `decimal`.
- **Rounding:** cents, `MidpointRounding.AwayFromZero`, the commercial rounding customers expect.
  - The monthly installment `M` is rounded.
  - Each month, interest = round(remaining × r) and principal = M − interest.
  - **The last installment repays whatever principal is left**, so the schedule always repays exactly the borrowed amount. With the defaults it ends up a few cents below `M`.
- **Default rates**, all configurable in `Mortgages` settings:
  - **Fixed: 3.65 %**, as on SCR-08.
  - **Variable: Euribor 2.75 % + margin 1.40 % = 4.15 %**, as on SCR-08/09/10 ("Euribor + 1.4 %", "4.15 %").
- **Reference values**, computed independently in Python's `decimal` and used as test oracles:

  | Loan | Monthly | Total interest | Total cost |
  |---|---|---|---|
  | €200,000 / 300 mo / 3.65 % | €1,017.41 | €105,222.16 | €305,222.16 |
  | €200,000 / 300 mo / 4.15 % | €1,072.31 | €121,692.17 | €321,692.17 |

- The spec's €942, €942.10 and €1,043.17 are **not** reproduced.
- Strategy classes use the spec's names: `IInterestCalculationStrategy` with `FixedRateStrategy` and `VariableRateStrategy`. Fig. 6's `calculateInterest(principal, term)` is `CalculateInterest`, which returns the total interest over the term.

## Alternatives considered

| Option | Why not |
|---|---|
| **Reproduce the spec's €942** | No formula gives €942 at 4.15 % (it needs about 2.94 %). We would have to fake a calculation. |
| **Choose rates so the spec's numbers fit** (e.g. variable ≈ 2.94 %) | It contradicts the rates the spec shows on screen ("4.15 %", "Euribor + 1.4 %"). The rates are the more deliberate part of the design, while the payments look like copy errors. |
| **`double` / `Math.Pow`** | Binary floating point can't represent cents exactly; schedules would drift by cents. |
| **Banker's rounding** (.NET default, to even) | Unusual for consumer statements: 1,017.405 would become 1,017.40. |
| **Flat interest or equal principal parts** | Not what the wireframes show: SCR-08/10 present one constant monthly "quota", which is an annuity. |

## Consequences

- Good:
  - Every number is reproducible and tested against an independent oracle.
  - Fixed and variable share one formula and differ only in where the rate comes from (Strategy).
  - Schedules repay exactly the principal.
- Bad / costs:
  - Our screens and API show different numbers from the spec's wireframes (€1,072.31 instead of €942). The demo should point to this ADR.
  - With these defaults the variable option costs more than the fixed one. That's realistic for the given rates, but it's the opposite of SCR-08's impression.
- Follow-ups:
  - Phase 7: the schedule is stored at signing.
  - Phase 8: variable recalculation when Euribor changes (ADR-M011).
  - Phase 10: early-repayment options use the same calculator.
