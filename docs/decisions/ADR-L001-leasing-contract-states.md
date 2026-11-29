# ADR-L001: Leasing contract states: Draft, Active, Rejected, Closed

- **Status:** Proposed
- **Date:** 2026-11-29
- **Area / owner:** Leasing / member 4
- **Spec deviation:** Yes. The state names differ from `euroglobe.sql`, and the spec never lists all states.

## Context

A leasing contract is configured, priced, signed and then paid monthly. The spec and its SQL file disagree on what states the contract goes through:
- Spec (`first-lab-assignment.pdf`) §9: `POST /api/leasing` returns `status: "draft"`, and `POST /api/leasing/{id}/approve` returns `status: "active"`.
- `euroglobe.sql` uses `PENDING` and `APPROVED`.
- Neither one says what happens when approval fails (spec §4.2 Fig. 2 and §6.5 Fig. 10 only say the contract "is not activated"), or how a contract ends.

Our evaluation already notes that the SQL file contradicts the spec's data model (`Evaluation.pdf`, criterion 7, quoted in [ADR-M001](ADR-M001-dbcontext-and-schema-per-module.md)).

The approval facade, the API and the monthly billing job all depend on one agreed set of states and transitions.

## Decision

- A contract has four states:

  | From | Action | To |
  |---|---|---|
  | (new) | quote created | `Draft` |
  | `Draft` | `Activate(firstBillingDate)`: all approval checks passed | `Active` |
  | `Draft` | `Reject(reason)`: an approval check failed, the reason is stored | `Rejected` |
  | `Active` | `RecordPayment(paidOn)`: one monthly fee collected, at most one a day | `Active` |
  | `Active` | `Close()`: only when every payment has been made | `Closed` |

- `Rejected` and `Closed` are final.
- **Contracts close only when fully paid; early termination is out of scope.**
- State changes only go through these guarded methods on `LeasingContract`; no setter is public. Any other transition throws `InvalidLeasingStateException` (code `INVALID_LEASING_STATE`) and leaves the contract unchanged. The API will report it as a conflict.
- **Billing dates come from a stored anchor.** `Activate` stores the first billing date as `BillingAnchor`. After each payment the next date is `BillingAnchor + PaymentsMade months`, and it becomes empty once the contract is fully paid. Because each date is computed from the anchor, and not from the previous date, there is no month-end drift: a lease anchored on 31 January bills on 28 February and then on 31 March again.
- Dates come from `IClock` ([ADR-J002](ADR-J002-iclock-and-simulated-clock.md)), never from the system clock.
- In JSON and in the database, states are written by name (`"Draft"`, `"Active"`, `"Rejected"`, `"Closed"`). JSON gets this from the `JsonStringEnumConverter` that `Program.cs` registers for the whole API.

## Alternatives considered

| Option | Why not |
|---|---|
| **`euroglobe.sql` names** (`PENDING` / `APPROVED`) | They contradict the spec's own API (§9). "Approved" also suggests a step between approval and the contract running, which leasing doesn't have: activation and the first payment happen together. |
| **A separate `Signed` state** between Draft and Active | Signing (TOTP) and approval happen in one request, so no contract would ever stay in `Signed`. |
| **Reject by deleting the draft** | The rejection reason would be lost, and the customer couldn't see why the lease was refused. |
| **Full State pattern** (one class per state) | Four states and four transitions are clearer as guarded methods on one class. A class per state would add code without adding behavior. |
| **Next date = previous date + 1 month** | `AddMonths` clamps at the end of a month, so a lease starting on the 31st would drift to the 28th forever. |
| **Early termination (`Active` → `Closed` before the last payment)** | Not in the spec or in our implementation plan. Allowing it would need settlement rules that nobody has defined. |

## Consequences

- Good:
  - The API's `"draft"` → `"active"` flow from the spec works, with our casing.
  - Every failed approval leaves a record with its reason.
  - The billing job can rely on `NextBillingDate` and `IsFullyPaid` and doesn't need its own date logic.
- Bad / costs:
  - The names don't match `euroglobe.sql`. Anyone reading the SQL file has to map `PENDING` → `Draft` and `APPROVED` → `Active`.
  - A customer who wants to end a lease early can't, until a later ADR defines termination.
- Follow-ups:
  - The approval facade (commit 3) calls `Reject` with the failing check's reason.
  - The service (commit 4) calls `Activate` and then `RecordPayment` for the first payment, and maps `InvalidLeasingStateException` to HTTP 409.
  - The billing job (commit 5) calls `RecordPayment`, then `Close` once the contract is fully paid. `RecordPayment` stores the payment day (`LastPaymentOn`), so the job never charges a contract twice on the same day (ADR-L005).
