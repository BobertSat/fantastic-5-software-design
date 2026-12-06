# ADR-M010: Termination after 90 days Delinquent, or by an admin; only from Delinquent

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Smart Mortgage lifecycle / member 3
- **Spec deviation:** Gap filled. Who and when are invented. Fig. 8's "or terminated" label on Active → Closed is narrowed (see ADR-M006).

## Context

Fig. 8 ends a mortgage in Closed when it is "fully repaid or terminated", with a Delinquent → Closed "contract terminated" transition. The spec never says who terminates a contract, after how long, or what happens to the remaining debt. There is no admin actor at all (`Evaluation.pdf`, criterion 3).

## Decision

- **Automatic:** the daily repayment job (ADR-M009) terminates a mortgage that has been **Delinquent for more than `Mortgages:TerminationAfterDelinquentDays` (90) days**, counted from `delinquent_since`.
  - Example: since 28 Dec, still Delinquent on day 90 (28 Mar), Closed on day 91 (29 Mar). Both boundaries are tested.
  - Actor `system`, reason "Delinquent for more than 90 days".
- **Manual (demo/admin, ADR-J006):** `POST /api/admin/mortgages/{id}/terminate` terminates a Delinquent mortgage now. Actor `admin`, 200 with the closed mortgage, 404 for an unknown id.
- **Only from Delinquent.** A paying Active mortgage is never terminated (409 from the state machine, ADR-M006). It closes only by being repaid.
- **Effect:**
  - state `Closed`, `closure_reason = Terminated`, `closed_at` set;
  - unsubscribed from Euribor (ADR-M012);
  - no further collection: the job only processes Active and Delinquent mortgages.
  - The schedule and its Overdue installments stay as the record of the outstanding debt.
- **Debt recovery after termination** (collections, selling the property) is **out of scope**: no module or screen in the spec covers it.

## Alternatives considered

| Option | Why not |
|---|---|
| **Never terminate automatically** | Fig. 8's "contract terminated" path would be reachable only by hand, and a forgotten delinquent mortgage would stay open forever. |
| **A shorter or longer limit** | 90 days past due is the common "default" threshold (e.g. EU/EBA guidance on non-performing exposures). It is configurable. |
| **Terminate from Active too** (literal Fig. 8 label) | There is no reason to end a paying customer's contract (ADR-M006). |
| **Write off or clear the schedule on termination** | It would erase the record of what is owed, which collections would need. |

## Consequences

- Good:
  - The whole Fig. 8 lifecycle is reachable and demo-able (simulated clock + run job, or the admin endpoint).
  - The rule is one number in configuration.
- Bad / costs:
  - The demo shows termination but not what happens to the debt afterwards.
  - The admin endpoint is unauthenticated, so it's restricted to Development (ADR-J006).
