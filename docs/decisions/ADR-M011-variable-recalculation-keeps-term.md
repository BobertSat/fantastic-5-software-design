# ADR-M011: Euribor is a set value; variable mortgages recalculate the installment and keep the term

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Smart Mortgage, Euribor Observer / member 3
- **Spec deviation:** Gap filled. The spec defines no Euribor source, value, or recalculation rule.

## Context

Variable rates are "based on the Euribor" (§6.1). "The Observer pattern notifies active variable-rate mortgages when the Euribor rate changes. The CentralBankAdapter provides the updated rate" (§6.2, Fig. 7). SCR-09 adds: "VariableRateStrategy recalculates automatically on Euribor updates". The spec doesn't say:
- **where Euribor comes from:** §9.4 says "EuriborUpdated is optional and can be replaced by a fixed rate for the academic demo", and §11.1 "Euribor changes? Optional; fixed rate is enough for demo";
- **what changes** when it moves: the installment, the term, or both;
- **which rate a contract starts with** if Euribor moves between choosing the rate (SCR-08) and signing (SCR-09).

`Evaluation.pdf`, criterion 8: "External services are not specified: … Euribor …". Our commitment (`EuroGlobe Bank Implementation.pdf`): "Euribor will be a configurable value instead of a live feed; changing it updates variable-rate mortgages."

## Decision

- **Source:** `CentralBankAdapter.GetCurrentEuriborAsync()` returns the **latest value in `mortgages.euribor_rates`**, or `Mortgages:DefaultEuribor` (2.75 %) until one has been set. Without a database, a configuration-only adapter is used, so the quote still works.
- **Setting it (demo/admin, ADR-J006):**
  - `PUT /api/admin/euribor { "rate": 0.0375 }`: a fraction from 0 to 0.20, at most 6 decimals. Negative Euribor isn't supported in the demo.
  - It stores a history row (`set_by = admin`), notifies the observers (ADR-M012), saves **everything in one transaction**, and audits `EURIBOR_SET` plus one `MORTGAGE_RATE_CHANGED` per affected mortgage.
  - The response says how many mortgages were updated.
  - `GET /api/admin/euribor` shows the current value, whether it's the default, and the last 20 values.
- **Recalculation keeps the remaining term** (SCR-09's "recalculates"):
  - new rate = new Euribor + the mortgage's own margin;
  - the principal still to be repaid through the **Scheduled** installments is re-amortized over the **same number** of Scheduled installments, on the same due dates (annuity, ADR-M004);
  - **Paid and Overdue installments keep their amounts**: they are history or debt already due;
  - `annual_rate` and `monthly_payment` are updated, and a `mortgage_rate_changes` row stores old/new Euribor, rate and payment.

  An unchanged rate is a no-op. Fixed-rate, unsigned, Rejected and Closed mortgages are never touched.
- **A variable contract is signed at today's Euribor.** Signing re-prices the chosen variable rate with the current Euribor before activating. The rate shown at SCR-08 is a quote; the Observer only covers signed mortgages, so a change in between would otherwise be lost.
- Reference values (Python `decimal` oracle): €200,000 / 300 months goes from €1,072.31 at 4.15 % to **€1,186.73** at Euribor 3.75 % (5.15 %), and to **€790.51** at Euribor 0 % (1.40 %).

## Alternatives considered

| Option | Why not |
|---|---|
| **A fixed Euribor (spec §9.4 / §11.1)** | Then the Observer pattern (spec §6.2, Fig. 7) would have nothing to observe. Our commitment says changing it must update mortgages. |
| **A live ECB/Euribor feed** | Not needed for the demo, adds an external dependency, and the demo needs to *control* the value to show the effect. |
| **Keep the installment, change the term** | Payments stay stable but the term jumps (and can become endless when rates rise). SCR-09 says "recalculates", and our rules say keep the term. |
| **Recalculate overdue installments too** | It would change debt that is already due and shown to the customer. Arrears are settled at the amounts that fell due. |
| **Lock the variable rate at the SCR-08 choice** | A variable contract that ignores the Euribor at signing isn't variable. |

## Consequences

- Good:
  - The demo can show "set Euribor, the variable mortgage's next payment changes" in two requests.
  - The schedule always repays exactly the principal.
  - Every change is stored and audited.
- Bad / costs:
  - Setting Euribor updates all subscribed mortgages in one transaction. Fine for a demo, but at bank scale this would be batched.
  - Negative Euribor isn't supported.
  - The quote, rate decision and signing all read the current value, so a customer can see a different installment at signing than at SCR-08. That's intended for variable rates and visible in the response.
