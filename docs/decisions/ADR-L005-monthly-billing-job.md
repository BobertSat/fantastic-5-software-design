# ADR-L005: Monthly leasing billing job

- **Status:** Proposed
- **Date:** 2026-11-29. **Updated 2026-12-06:** a failed charge is logged with the account's error code.
- **Area / owner:** Leasing / member 4
- **Spec deviation:** Gap filled (the spec says billing is monthly and automatic, nothing more)

## Context

After approval (ADR-L004) the first fee is paid and the contract has a `NextBillingDate`. Every later fee must be collected automatically (spec `first-lab-assignment.pdf`: monthly billing is automatic). The shared job infrastructure ([ADR-J001](ADR-J001-own-job-scheduler.md), `docs/jobs/how-to-write-a-job.md`) requires jobs to be idempotent, to take time only from the job's clock ([ADR-J002](ADR-J002-iclock-and-simulated-clock.md)), to work in batches and to report per-item failures. Missed runs are caught up with a single run, and the demo moves the clock forward by whole months.

## Decision

- `LeasingBillingJob`: name `leasing-billing`, schedule `JobSchedule.DailyAt(02:00 UTC)`. It runs **daily**, not monthly, because every contract has its own billing day.
- **Each run** uses `today = context.Clock.Today`:
  1. Load, in batches of 100, the `Active` contracts with `NextBillingDate <= today` that were **not already paid today** (`LastPaymentOn < today`). The `(state, next_billing_date)` index serves this query.
  2. For each one: debit the fee, then `RecordPayment(today)`, audit `LEASING_PAYMENT`. If that was the last payment: `Close()` and audit `LEASING_CLOSED`. Save that contract on its own.
  3. Report each contract with `ReportProcessed` or `ReportFailed`.
- **Idempotency:** `LastPaymentOn` (set by `RecordPayment`) means a second run on the same day charges nothing. The contract itself refuses a second payment dated the same day.
- **One payment per contract per run.** A contract two months behind (for example after the demo clock jumped) catches up one payment a day, never two charges at once.
- **Failed debit:** the job logs a warning, calls `ReportFailed`, skips the contract and carries on with the others. Its billing date doesn't move, so the next day's run tries again. Every exception except cancellation counts as "not paid" here (one bad contract must not stop the run); the log line names the `AccountOperationException` code when there is one (`INSUFFICIENT_FUNDS`, `ACCOUNT_NOT_ACTIVE`, `GROUP_ACCOUNT_DEBIT`, …), and the exception type otherwise. Other errors (database, audit) escape and mark the run Failed, as J001 asks.
- **Cancellation** is checked before each batch and each contract. Once a debit has succeeded, the payment, audit and save finish with `CancellationToken.None`, so a shutdown can't leave money taken but not recorded.
- **Ledger reference:** every leasing debit, at approval and in this job, uses the `DebitAsync` overload with `LedgerLine`s (`Withdrawal`, `"Leasing {id} payment {n}"`, plus `"Leasing {id} down payment"` at approval) and `reference = contract id`.
- **Registered only with a database.** `AddLeasingModule` calls `AddRecurringJob<LeasingBillingJob>()` only when `ConnectionStrings:EuroGlobe` is set. The job registry builds every job the first time it is used, and a job whose `DbContext` can't be created would break the job list for every module. Leasing references `EuroGlobe.Jobs` only for that call; the job itself uses Contracts.

## Risks

- **R3, a double charge after a crash.** `IAccountService.DebitAsync` has no idempotency key. If the process dies after the debit but before the save, the contract still looks unpaid and the next run charges again.
  - *Mitigation:* the ledger entry carries the contract id as its reference and names the payment number. This **doesn't prevent** a double charge, but it **makes one detectable**: two ledger entries with the same reference and the same payment number.
  - The real fix needs an idempotency key in `IAccountService` (a Contracts change owned by module 2).
- A balance that stays too low means a warning every day. Dunning, late fees and suspending the contract are out of scope.

## Alternatives considered

| Option | Why not |
|---|---|
| **Monthly schedule (one run on the 1st)** | Contracts start on any day. A daily run bills each one on its own date. |
| **Catch up every missed payment in one run** | A long-overdue customer would be charged several fees at once, and one failure in the middle would leave a half-paid catch-up. |
| **A `billed_for_period` column** | `LastPaymentOn` plus the anchor-based `NextBillingDate` (ADR-L001) already say which period is paid. |
| **Save the whole batch at once** | One failed save would lose the record of payments that had already been taken. |
| **Register the job even without a database** | Breaks the shared job registry for teammates running without Docker. |

## Consequences

- Good:
  - Running the job any number of times on a day is safe, which is what the scheduler's single catch-up run and the demo's "run now" button need.
  - A customer without money doesn't block billing for anyone else.
- Bad / costs:
  - Up to a day passes between a payment's due date and the next try.
  - The double-charge risk above remains until Contracts offers idempotent debits.
- Follow-ups:
  - Ask module 2 for an idempotency key on `DebitAsync` (or a lookup of ledger entries by reference), then make the job check it before charging.
