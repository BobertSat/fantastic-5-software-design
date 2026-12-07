# ADR-M016: Moving money across modules: save, call, commit, compensate

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Smart Mortgage ↔ Accounts (member 2) / member 3
- **Spec deviation:** Gap filled (the spec shows the calls, not their failure handling)

## Context

Several mortgage actions change the mortgage **and** move money in the Accounts module:
- signing pays out the loan (Fig. 1 `disburseLoan(accountId, amount)` → "Credit account balance"),
- repayments debit installments (Phase 9),
- early repayment debits extra principal (Phase 10).

The two modules have separate DbContexts and schemas (ADR-M001) and talk only through `IAccountService` (Contracts). So there is **no single database transaction** that covers both. The spec draws only the happy path. Its own risk table asks for "Locking + executed state" against double withdrawals (§11.5) without saying how.

Anything that fails between the two writes leaves one of these:
- **money without a mortgage:** the account is credited, but the mortgage is still Approved;
- **a mortgage without money:** Active and owing installments, but never paid out.

`IAccountService` throws `AccountOperationException` with a `Code` (Contracts) for expected failures, such as an inactive account, insufficient funds or a concurrent update.

## Decision

Every mortgage action that moves money uses this order:

1. **Begin** a transaction on the mortgages DbContext and **apply** the domain changes (state, schedule, balances).
2. **`SaveChanges`** inside the transaction, **without committing**. Constraint and concurrency problems surface here, before any money moves (409 `CONCURRENT_UPDATE`).
3. **Call `IAccountService`** (`CreditAsync` / `DebitAsync`).
   - If it throws `AccountOperationException`: **roll back** and answer **422** with the account module's code (e.g. `ACCOUNT_NOT_ACTIVE`, `INSUFFICIENT_FUNDS`).
   - Any other exception also rolls back (the transaction is disposed) and is a 500.
4. **Commit.**
   - If the commit fails **after** the money moved: **compensate** with the reverse call (debit for a credit, credit for a debit), write a `MORTGAGE_COMPENSATION` audit entry, and fail the request (500). The mortgage is unchanged.
   - If the compensation itself fails: log at Critical and write `MORTGAGE_COMPENSATION_FAILED` with the amount and account, so a person can reconcile.

Money calls and the commit ignore request cancellation (`CancellationToken.None`), so a closed browser tab can't stop the sequence halfway. Before a **debit** we check `GetAvailableBalanceAsync` first, so the common "not enough money" case doesn't even start a transaction (Phase 9). Audit entries are written **after** a successful commit (`MORTGAGE_DISBURSED`, state changes), so the log never claims something that was rolled back.

Signing is the first user of this pattern; the tests prove all four outcomes:
- success,
- a failed credit rolls back (state stays Approved, no schedule, no money),
- a failed commit is compensated (net €0 in the account, `MORTGAGE_COMPENSATION` audited),
- signing twice gives 409 and pays once.

## Alternatives considered

| Option | Why not |
|---|---|
| **Call Accounts first, then save the mortgage** | A save failure after the money moved (e.g. a concurrent update) would be more likely than a commit failure, so compensation would run often. |
| **Save and commit first, then call Accounts** | A failed credit would leave an Active mortgage with no money. Undoing it means a second state change and audit noise. |
| **Distributed transaction / 2PC** | Not available across our modules and services, and a heavyweight answer for a monolith. |
| **Outbox + asynchronous saga** | The most robust option at scale (retries, exactly-once). But it adds a message table, a worker and eventual consistency to every money flow, and the customer wouldn't see the result in the same request (SCR-09 shows "funds released" immediately). |
| **Reserve, then capture** (`ReserveAsync`) | Fits debits from the customer, not paying money in. We may use it for repayments if member 2's reservations fit. |

## Consequences

- Good:
  - Each failure mode has a defined, tested outcome.
  - The customer sees the result immediately.
  - The rare unrecoverable case is audited, not silent.
- Bad / costs:
  - A small window remains: if the commit **and** the compensation both fail, the money is out with no mortgage, which needs manual reconciliation (audited).
  - `CreditAsync`/`DebitAsync` take no idempotency key, so retries must not happen blindly. Member 2's `TransferReservedAsync` has one; asking for the same on credit and debit would close this gap.
- Follow-ups: Phases 9 and 10 reuse this sequence for debits.
