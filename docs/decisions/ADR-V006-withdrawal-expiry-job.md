# ADR-V006: Withdrawal expiry job

- **Status:** Proposed
- **Date:** 2026-12-02. **Updated 2026-12-06:** releases go to the real accounts module (ADR-V002); the risk below still applies.
- **Area / owner:** Shared Vaults / member 4
- **Spec deviation:** Gap filled (the spec says requests expire automatically, not how)

## Context

- Spec (`first-lab-assignment.pdf`):
  - §4.3: a request that "fails to reach this quorum within an exact 24-hour time window expires automatically".
  - §9.5 and §11.1: expired means "mark expired, release funds, notify".
  - §11.4: the expiry "prevents indefinite fund reservation".
- A vote already expires an overdue request on the spot (ADR-V005), so no late vote can pay out. Without a job, though, a request nobody votes on keeps its money reserved forever.
- The shared job infrastructure ([ADR-J001](ADR-J001-own-job-scheduler.md), `docs/jobs/how-to-write-a-job.md`) requires jobs to be idempotent, to take time from `context.Clock`, to work in batches, to honour cancellation, and to report per-item failures.

## Decision

- `WithdrawalExpiryJob`: name `vault-withdrawal-expiry`, schedule `JobSchedule.Every(5 minutes)`.
- **Each run**, with `now = context.Clock.UtcNow`:
  1. Load, in batches of 100, the ids of `Pending` requests with `ExpiresAt <= now`, oldest first. The `(status, expires_at)` index serves this query.
  2. For each one, in its own transaction:
     - lock the row (`SELECT … FOR UPDATE`, the same lock a vote takes);
     - skip it if it is no longer Pending, because a vote got there first;
     - otherwise `Expire(now)`, save, **release** the reserved amount through the gateway, and commit;
     - audit `VAULT_WITHDRAWAL_EXPIRED`, notify all Active members, and `ReportProcessed`.
- **Idempotent:** a request handled once is no longer Pending, so a second run finds nothing.
- **Racing a vote:** both take the same row lock, so exactly one of them decides the request. Either the vote executes it and the job then skips it, or the job expires it and the vote then gets 409. Tests cover both orders.
- **A failing release** (`VAULT_ACCOUNT_UNAVAILABLE`): roll back, log a warning, `ReportFailed`, and carry on with the others. The request stays Pending, so the next run tries again.
- **Cancellation** is checked before each batch and each request. Once a release has succeeded, the commit and audit no longer honour the cancellation token.
- **Registered only with a database** (`ConnectionStrings:EuroGlobe` set). The job registry builds every job the first time it is used, and a job whose `DbContext` can't be created would break the job list for every module. The vaults module references `EuroGlobe.Jobs` only for `AddRecurringJob`.
- With a database, this job is registered before a test's own job. `JobHistoryPersistenceTests` in the jobs module read `overview.Jobs[0]`, so that one line now finds its job by name. The same change is in the leasing PR (#17).

## Risks

- **A double release after a crash.** If the process dies after the release but before the commit, the request is still Pending, and the next run releases its amount again. Reservations in Contracts are per account, not per request, so the second release would take money reserved for another request.
  - The window is a single commit.
  - The audit log shows a missing `VAULT_WITHDRAWAL_EXPIRED` entry for a released amount.
  - It goes away once the accounts module supports reservations per reference; the payouts already have one (ADR-V002), the reservations don't.
- **Releasing more than is reserved** makes the accounts module throw a plain `InvalidOperationException`, not an `AccountOperationException`, so the job doesn't report it per request: the whole run fails, and every later run fails on the same request until it is fixed by hand. Asked member 2 to change it (ADR-V002).

## Differences from the spec

| Spec | Ours | Why |
|---|---|---|
| §4.3 "expires automatically" in "an exact 24-hour" window | a request is expired from exactly `ExpiresAt`: at once when someone votes, otherwise by the job within 5 minutes plus one scheduler tick | votes can never succeed late (ADR-V005); the job only frees money, so a few minutes don't matter |

## Alternatives considered

| Option | Why not |
|---|---|
| **Run every minute** | Twelve runs an hour for a delay nobody sees; 5 minutes is the guide's sweet spot for "soon". |
| **A timer per request** | Lost on restart, and impossible across app instances. |
| **Only lazy expiry (on vote or read)** | A request nobody touches would keep its money reserved for ever (§11.4). |
| **`SKIP LOCKED` instead of waiting for the lock** | Waiting is short (one vote) and lets the job see the final state, so nothing is retried for nothing. |

## Consequences

- Good:
  - Reserved money comes back without anyone acting.
  - Running the job any number of times, or with "run now" from the demo endpoints, is safe.
- Bad / costs:
  - The double-release risk above remains until reservations carry a reference.
