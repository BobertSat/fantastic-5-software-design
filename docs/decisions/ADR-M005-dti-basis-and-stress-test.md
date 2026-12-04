# ADR-M005: DTI uses the higher installment; the stress test is informational

- **Status:** Proposed
- **Date:** 2026-11-30
- **Area / owner:** Smart Mortgage scoring / member 3
- **Spec deviation:** Gap filled (the spec gives limits but not the formulas or the order of steps)

## Context

The spec requires "a maximum Debt-to-Income (DTI) ratio of 35 % and a maximum Loan-To-Value (LTV) limit of 85 %, enforcing a minimum down payment of 15 %" (§4.1, Fig. 1). SCR-07 shows four checks: Credit Bureau, DTI Limit, Central Bank LTV, and "Stress Test (+200bps)". It doesn't define:

1. **Which installment goes into DTI.** Fig. 1 computes DTI *before* the customer chooses fixed or variable (`selectStrategy` comes after approval, SCR-08), so the installment isn't known yet at scoring time.
2. **What DTI includes.** SCR-06 shows income €4,800, existing debt €250 and "Calculated DTI 24.8 %". That equals (250 + 942) / 4,800, so the spec counts **existing debt plus the new installment**, using its (incorrect, ADR-M004) €942 installment.
3. **What the stress test does.** SCR-07 lists it with PASS, but the spec never says whether a failed stress test rejects the application.
4. **Whether the limits are inclusive.** Is exactly 35 % allowed?

Our evaluation notes the missing formulas (`Evaluation.pdf`, criterion 3).

## Decision

- **DTI = (existing monthly debt + installment) / net monthly income**, the same terms as SCR-06.
- **The installment is the higher of the fixed and the variable installment** for the requested amount and term. Approval then holds whichever option the customer picks on SCR-08.
- **LTV = amount / property value.**
- **Both limits are inclusive:** DTI ≤ `MaxDti` (0.35), LTV ≤ `MaxLtv` (0.85). 85 % LTV is exactly the 15 % minimum down payment.
- Ratios are **compared exactly** in `decimal`, then **stored rounded to 6 decimals** (`numeric(9,6)`). Tests pin both boundaries: DTI exactly 35 % passes and 35.01 % fails, LTV exactly 85 % passes and one cent more fails.
- **Stress test:** DTI recomputed with the installment at the higher offered rate **+ `StressTestBps` (200 bps)**. It is shown on SCR-07 and stored, but marked **informational**: it **never blocks** approval.
- The rules run in SCR-07 order (credit bureau, DTI, LTV, stress test). The application is approved when every non-informational rule passes. Every failed rule adds a readable reason, e.g. "Debt-to-income ratio 35.01 % is above the 35 % limit."
- Because our installments are correct (ADR-M004), the SCR-06 example scores **27.55 %** DTI, not 24.8 %, and **32.44 %** under stress, not 31.2 %.

## Alternatives considered

| Option | Why not |
|---|---|
| **DTI on the fixed installment, or on whichever the customer prefers** | The choice happens *after* approval (Fig. 1, SCR-08). Approving on the cheaper option lets a customer then choose the dearer one and exceed 35 %. |
| **DTI on the installment only, without existing debt** | Contradicts SCR-06's own 24.8 % and isn't what DTI means. |
| **A failed stress test rejects** | The spec only lists it with PASS and never says it blocks. Blocking would silently tighten the 35 % rule to about 30 % at today's rates. As information it still warns the customer. |
| **Exclusive limits (< 35 %)** | "Maximum … of 35 %" reads as inclusive, and inclusive is the usual banking convention. |
| **Compare rounded ratios** | Rounding first could let 35.00004 % pass. Exact comparison is the conservative choice, and storage rounding is only for display. |

## Consequences

- Good:
  - Approval holds for both rate choices.
  - Every number on SCR-07 is reproducible, with an independent test oracle.
  - The boundaries are tested.
- Bad / costs:
  - Using the higher installment is slightly stricter than necessary for customers who will choose fixed.
  - Our DTI values differ from the spec's example screens (see ADR-M004).
- Follow-ups: the application service (Phase 6b) stores the report and reasons. Changing the rate after approval never requires re-scoring.
