# ADR-I006: Charging and investing the card round-up

- **Status:** Proposed
- **Date:** 2026-12-05
- **Area / owner:** Investments / member 5
- **Spec deviation:** Partly. Round-ups are opt-in, and a failed round-up is recorded instead of retried.

## Context

- Spec (`first-lab-assignment.pdf`): card payments are rounded up to the next euro and the difference is invested asynchronously after the payment (§6.9, Fig. 14); round-up = ceil(x) − x; investment failures must not affect payments (§3.3).
- Our evaluation (`Evaluation.pdf`, criterion 2, Weak): round-ups have no acceptance criteria. Criterion 8: the event has no event id.
- ADR-I001 and PR #19: Payments charges only the purchase and publishes `PaymentCompleted(TransactionId, UserId, Amount, RoundedAmount, Currency, AccountId?)`. Investments applies the user's settings, gets a price, and only then debits the round-up with a `RoundUp` ledger line referencing the payment. If anything fails before the debit, no money is taken.
- `InMemoryEventBus` runs every handler in the background and catches its exceptions. Events are not stored, so an event published while the app is down or that crashes the handler is lost.
- `IAccountService.DebitAsync` does **not** reject a reference it has already seen, so Investments must make sure it never charges one payment twice.
- `PaymentCompleted` has no account id yet (requested on #34).

## Decision

- **`RoundUpSubscriber`** (hosted service) subscribes to `PaymentCompleted` and runs **`RoundUpInvestor`** in a new DI scope per event. It is registered only when there is a database.
- **Steps**:
  1. Ignore `RoundedAmount ≤ 0` and non-EUR payments (spec §9.4).
  2. **Opt-in:** without a `round_up_settings` row, or with round-ups turned off, stop. No money is taken and no price API is called.
  3. Amount = `RoundedAmount × multiplier` (1–10×).
  4. **Claim the payment:** insert a `round_up_receipts` row whose primary key is the payment's transaction id. If the insert hits the unique key, the payment was already handled and the replay stops here. This is what guarantees a single charge.
  5. Split the amount with the allocation strategy (ADR-I002) and **price every part** (ADR-I003/I005). If any price is missing: receipt `Failed / PRICE_UNAVAILABLE`, nothing charged.
  6. **Charge once:** `DebitAsync(account, [LedgerLine(amount, RoundUp, "Round-up investment")], reference: transactionId)`. The ledger then shows the purchase and its round-up under the same reference.
     - `CONCURRENT_UPDATE` is retried (3 attempts).
     - Any other `AccountOperationException` (`INSUFFICIENT_FUNDS`, `KYC_NOT_VERIFIED`, …) → receipt `Skipped` with that code.
     - An unexpected error → `Failed / DEBIT_FAILED`.
     - On success the receipt is saved as `Charged` with the account id right away.
  7. **Invest:** save the orders (`InvestmentOrder.CreateRoundUp`), the holdings and receipt `Completed` in one `SaveChanges`.
     - A conflict with a parallel round-up of the same user (`xmin` or the unique holding/portfolio index, ADR-I004) is retried from fresh data. Since ADR-I008 the save also takes a per-user lock, so parallel writers wait instead of conflicting.
     - If it still fails, the receipt stays `Charged` with `INVESTING_FAILED`, so the money is never silently lost.
- **Account:** the card's own account (`PaymentCompleted.AccountId`), where the purchase was paid. If it can't take a EUR round-up (not EUR, not individual, not active, not the user's) or the event has no account id, the user's oldest active individual EUR account. The round-ups page says so.
- **Receipt states:** `Pending → Charged → Completed`, or `Pending → Skipped` (expected reason, no money taken) / `Failed` (technical reason, no money taken).
- **Audit** (`IAuditLog`): `ROUND_UP_INVESTED`, `ROUND_UP_SKIPPED`, `ROUND_UP_FAILED`, `ROUND_UP_INVESTING_FAILED`. Accounts already audits the debit itself. A failing audit log never undoes or repeats a round-up.
- **Acceptance criteria** (tests in `RoundUpInvestorTests` and `CardRoundUpEndToEndTests`):
  - €2.40 coffee, round-ups on (1×, Bitcoin) → €2.40 + €0.60 charged, 0.60 € of BTC bought, balance 100 → 97.00.
  - Round-ups off or never turned on → only €2.40 charged.
  - €5.00 or a USD payment → nothing.
  - 3× with a 70/30 split → €1.80 charged once; €1.26 BTC, €0.54 SPY.
  - The same event twice, even in parallel → charged and invested once.
  - Six payments of one user in parallel → all six invested, no units lost.
  - A price missing for one asset → nothing charged.
  - Not enough money → `Skipped / INSUFFICIENT_FUNDS`, nothing bought; the payment itself is unaffected.

## Alternatives considered

| Option | Why not |
|---|---|
| Round-ups on by default | Invests a customer's money without their consent; the settings screen (SCR-24) is where they agree. |
| Rely only on the portfolio's in-memory check (PR #13) | Empty after a restart; and it runs after the debit, so the account would already be charged twice. |
| Ask Accounts to reject a repeated reference | Changes a shared contract other modules rely on; the receipt key does the same inside our own schema. |
| Debit and invest in one database transaction | Accounts and Investments have separate DbContexts and schemas (ADR-M001); the `Charged` state covers the gap instead. |
| Retry a skipped round-up later (outbox / job) | A round-up is small and optional; recording why it was skipped is enough for the course. |

## Consequences

- Good:
  - A round-up is charged at most once and never lost silently: every claimed payment ends `Completed`, `Skipped`, `Failed`, or `Charged` with a reason.
  - Payments are never delayed or failed by investing.
  - The spec's ceil(x) − x rule now has acceptance criteria.
- Bad / costs:
  - If the app stops between the debit and saving `Charged`, the ledger has the `RoundUp` entry but the receipt stays `Pending`. Reconciliation by reference is possible, but not automated.
  - Events lost by the in-memory bus are not replayed.
  - One price call per asset per payment.
- Follow-ups:
  - ~~Round-up settings endpoints (opt in, multiplier, split).~~ Done in ADR-I007.
  - A job that finishes `Charged` receipts with `INVESTING_FAILED`.
  - Use `PaymentCompleted.AccountId` once Payments adds it.
