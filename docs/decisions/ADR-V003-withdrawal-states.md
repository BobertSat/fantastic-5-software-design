# ADR-V003: Withdrawal request states

- **Status:** Proposed
- **Date:** 2026-12-02
- **Area / owner:** Shared Vaults / member 4
- **Spec deviation:** Yes. Expired requests release their funds, against Story 2c.

## Context

- Spec (`first-lab-assignment.pdf`):
  - Story 2b: a new request "records a PENDING_APPROVAL status".
  - Story 2c: if the second signature doesn't come within 24 hours, the request "automatically cancels and funds remain locked".
  - §4.3: a request that "fails to reach this quorum within an exact 24-hour time window expires automatically".
  - §9.3: statuses `pending`, `executed`, `rejected`, and `approvals: 1` right after creation.
  - §9.5: "If expired (24h): mark expired, release funds, notify".
  - §11.1: "Withdrawal expires? Becomes expired, funds released, members notified".
  - §11.2: "Reject cancels and releases funds".
  - §11.4: the 24-hour expiry "prevents indefinite fund reservation".
  - The traceability table lists the State pattern for vault withdrawals; §6.3 describes the pattern.
- `euroglobe.sql` has no withdrawal table. Fig. 15 has `WithdrawalRequest(status VARCHAR(24), approval_count SMALLINT)`.

The spec contradicts itself on expiry: Story 2c keeps the funds locked, while §4.3, §9.5, §11.1 and §11.4 release them.

## Decision

**States:** `Pending` → `Executed` | `Rejected` | `Expired`, with the **State pattern**. `IWithdrawalState` has one class per status (`PendingState`, plus `ExecutedState`, `RejectedState` and `ExpiredState` sharing a `ClosedState` base). `WithdrawalRequest` delegates `Approve`, `Reject`, `Expire`, `MarkExecuted` and `Fail` to the state for its current status.

| Action | `Pending` | `Executed` / `Rejected` / `Expired` |
|---|---|---|
| `Approve(user)` | records an Approve vote; 409 `ALREADY_VOTED` if the user voted; 409 `WITHDRAWAL_EXPIRED` once expired | 409 `INVALID_WITHDRAWAL_STATE` |
| `Reject(user)` | records a Reject vote and the request becomes `Rejected`; 409 as for approve | 409 |
| `Expire(now)` | `Expired` from `ExpiresAt` on; 409 `NOT_YET_EXPIRED` before | 409 |
| `MarkExecuted(now)` | `Executed` (the approval chain paid out, ADR-V004) | 409 |
| `Fail(reason)` | `Rejected` with `FailureReason` (the chain stopped) | 409 |

**Votes:**
- The initiator's request counts as their approval, so a new request has 1 approval (§9.3).
- Each member votes once (`WithdrawalApproval`, one per request and user).
- **The one exception is the initiator cancelling their own request.** They may vote Reject on it while it's Pending, which changes their implicit Approve into a Reject; it ends as `Rejected`, and its funds are released like any reject. The initiator can't Approve again (409).
- A single Reject from any member ends the request (§11.2, SCR-19 "Cancels request").

**Expiry:**
- `ExpiresAt = CreatedAt + Vaults:WithdrawalExpiry` (default 24 h).
- The request is expired **from exactly `ExpiresAt`** (`now >= ExpiresAt`); one tick earlier it can still be approved.

**Funds:** reserved when the request is created (ADR-V005). They are **released** when it ends as `Rejected` (vote, cancel or chain failure) or `Expired`, and paid out when it's `Executed`.

## Differences from the spec

| Spec | Ours | Why |
|---|---|---|
| Story 2c: expired funds "remain locked" | released | §4.3, §9.5, §11.1 and §11.4 all say released; locking money forever defeats "prevents indefinite fund reservation" |
| `PENDING_APPROVAL` (Story 2b), `'PENDING'` (Table 8.5), `"pending"` (§9.3) | `Pending` | one name, written as an enum name (ADR-M002) |
| `executed` / `rejected` (§9.3), "expired" (§9.5) | `Executed`, `Rejected`, `Expired` | enum names |
| Fig. 15 `status VARCHAR(24)` | `varchar(20)` | the team's enum column width (ADR-M002) |
| Fig. 15 `approval_count SMALLINT` | counted from the vote rows | who voted and when must be stored anyway; a separate count could drift |
| Only a member's vote rejects | the approval chain's refusal also ends as `Rejected`, with `failureReason` | §6.7: "the chain stops and the withdrawal is rejected" |
| No way to withdraw your own request | the initiator may cancel by voting Reject | a member who made a mistake shouldn't have to wait 24 hours with money reserved |

## Alternatives considered

| Option | Why not |
|---|---|
| **A `switch` on the status in every method** | Every action repeats the same checks; the State pattern keeps one place per status. |
| **Keep expired funds locked (Story 2c)** | Contradicts four other sections; money could be locked for ever. |
| **Count the initiator's vote separately** | §9.3 returns `approvals: 1` at creation; a separate rule would complicate the threshold. |
| **A separate `Cancelled` state** | The effect is the same as a reject (funds released, request over); the spec has no such state. |

## Consequences

- Good:
  - Every allowed and refused transition has a test, including the boundary exactly at `ExpiresAt`.
  - Closed requests can't be changed by anything.
- Bad / costs:
  - The initiator's original approval is overwritten when they cancel; the audit log keeps the history.
