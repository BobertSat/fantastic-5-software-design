# ADR-M006: Mortgage state machine, state names and automatic approval

- **Status:** Proposed
- **Date:** 2026-11-30
- **Area / owner:** Smart Mortgage lifecycle / member 3
- **Spec deviation:** Yes. One state name for all sections, termination only from Delinquent, and approval automatic.

## Context

The spec models the lifecycle with the State pattern (§6.3, Fig. 8): UnderReview → Approved/Rejected, Approved → Active, Active ⇄ Delinquent, then Closed. It is unclear on three points:

1. **State names disagree across the document:** `PENDING_REVIEW` (§2.2 Story 1), `UnderReview` (Fig. 1, Fig. 8, SCR-07), `pending_review` (§9.3), and `PENDING` in the SQL, which has no Delinquent at all. See `Evaluation.pdf`, criterion 7: "State values are never listed, and they disagree across sections."
2. **Who approves.** Fig. 1 approves synchronously right after computing DTI. Story 1 says the application "must transition into a PENDING_REVIEW state". Table 8.3 has an SCR-07 button that "Advances state from UnderReview to Approved". No bank employee or admin actor exists. `Evaluation.pdf`, criterion 3: "Who approves a mortgage? … No bank-employee or admin actor exists."
3. **Transition details** that Fig. 8 leaves open:
   - Fig. 8 labels Active → Closed "fully repaid **or terminated**", but describes termination elsewhere only from Delinquent ("contract terminated").
   - It doesn't say whether early repayment (SCR-10) is allowed while Delinquent.
   - It doesn't say whether the rate can be chosen again, or what happens when signing without a rate.

Our commitment (`EuroGlobe Bank Implementation.pdf`): "automated scoring … Full lifecycle: UnderReview → Approved → Active ↔ Delinquent → Closed."

## Decision

- **State names** are exactly the Fig. 8 names, used everywhere (API, database, code): `UnderReview`, `Approved`, `Rejected`, `Active`, `Delinquent`, `Closed`. `Closed` carries a `closureReason`, either `Repaid` or `Terminated`. The JSON form follows ADR-M002.
- **State pattern for real:** each state is a class (`UnderReviewState`, `ApprovedState`, `ActiveState`, `DelinquentState`, `RejectedState`, `ClosedState`) that overrides only the operations it allows. The base class refuses everything else with `InvalidMortgageStateException`, which becomes **409** `INVALID_MORTGAGE_STATE` (ADR-M018). The aggregate's state and lifecycle fields have **private setters**, so no code can bypass the state classes.
- **Allowed operations** (every other state × operation pair is a 409, and a test covers all 54 pairs):

  | State | Allowed → result |
  |---|---|
  | UnderReview | approve → Approved; reject (with reasons) → Rejected |
  | Approved | choose rate → Approved (choosing again replaces it); sign → Active (**only once a rate is chosen**) |
  | Active | overdue → Delinquent; early repayment (stays Active); fully repaid → Closed(Repaid) |
  | Delinquent | regularized → Active; terminate → Closed(Terminated) |
  | Rejected, Closed | none (final) |

- **Termination only from Delinquent.** A healthy Active mortgage is never terminated; it can only be repaid. This narrows Fig. 8's "fully repaid or terminated" label to the spec's own Delinquent → Closed "contract terminated" path. The rules for when termination happens are in ADR-M010.
- **No early repayment while Delinquent.** Overdue installments must be paid first (the pay-overdue endpoint, ADR-M009).
- **Closing unsubscribes from Euribor updates**, as spec §6.2 says: "A mortgage is unsubscribed when it is finalised."
- **Every transition is recorded** in `mortgage_state_transitions` with from, to, reason, time and actor (`user:{id}`, `system` or `admin`). The application service also writes it to `IAuditLog` as `MORTGAGE_STATE_CHANGED`, so the NFR §3.4 audit trail covers state changes.
- **Automatic approval in the same request (Fig. 1):** submitting creates the mortgage in **UnderReview** (recorded and audited). The scoring runs immediately (ADR-M005) and moves it to **Approved** or **Rejected** with actor `system` (recorded and audited). The response returns the final state and the scoring report. Story 1's "transition into a review state" really happens and is visible in the history, but it doesn't last. Implemented in Phase 6b.

## Alternatives considered

| Option | Why not |
|---|---|
| **Use `PENDING_REVIEW` / snake_case names** | Fig. 8, the State pattern diagram itself, uses `UnderReview`. Mixing names is the inconsistency our evaluation criticised. |
| **A `switch` on an enum instead of state classes** | It works, but it isn't the State pattern the spec asks for (§6.3), and every new operation would touch one large method. |
| **Manual approval by a bank employee** (UnderReview until an admin approves) | No such actor, screen or endpoint exists in the spec. It contradicts Fig. 1's synchronous flow and our commitment to "automated scoring". |
| **Allow termination from Active** (literal Fig. 8 label) | No business reason to terminate a paying customer's mortgage, and no screen for it. The narrower rule matches the spec's other termination path. |
| **Allow early repayment while Delinquent** | It would let a customer repay principal while installments stay overdue. Paying the arrears first is the norm. |

## Consequences

- Good:
  - One vocabulary across the spec figures, the API and the database.
  - The State pattern is enforced by the compiler (private setters) and by an exhaustive matrix test.
  - A full, audited history of every application.
- Bad / costs:
  - UnderReview lasts milliseconds, so the SCR-07 "Proceed" button only moves the UI forward and changes no state.
  - Termination from Active, allowed by a literal reading of Fig. 8, is refused (409).
- Follow-ups:
  - Phase 6b: application service and audit.
  - Phase 7: signing with disbursement.
  - Phases 9/10: delinquency, termination and early repayment use these operations.
