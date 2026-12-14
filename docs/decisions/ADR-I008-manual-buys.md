# ADR-I008: Buying investments from the app (manual buys)

- **Status:** Proposed
- **Date:** 2026-12-05
- **Area / owner:** Investments / member 5
- **Spec deviation:** Gap filled. SCR-23 has an "Invest" action, but the spec gives no endpoint, limits or confirmation rules.

## Context

- Spec (`first-lab-assignment.pdf`): customers can invest from SCR-23; money movements need strong customer authentication (§3.4 SCA), and only KYC-verified customers may use financial products.
- Other modules already confirm money movements with a 2FA code through `IScaService` (Accounts transfers, Vaults withdrawals, Leasing approvals). Identity's `TotpScaService` accepts each code **only once**.
- `IAccountService.DebitAsync(lines, reference)` is all-or-nothing but does not reject a repeated reference. `CreditAsync` can put money back.
- Investments and Accounts have separate database contexts (ADR-M001), so the debit and the saved order can't be one transaction.
- ADR-I003: when a price API is down, the last known price is returned with `IsStale = true`.
- While writing the tests, six parallel round-ups of one user sometimes lost one: optimistic retries (3 attempts) are not enough when many writers race for the same portfolio (ADR-I006).

## Decision

- **`POST /api/investments/orders`** `{ asset, amountEur, totpCode, accountId? }` → **201** with the order. Logic in `IManualBuyService` (Investments module).
- **Steps** (cheap checks first, so a wrong request doesn't use up the user's code):
  1. Validate: a catalog asset; €1.00–€10,000.00 with at most 2 decimals; a code is given → else 400 `VALIDATION_FAILED` naming the field.
  2. KYC-verified → else 422 `KYC_NOT_VERIFIED`.
  3. Account: the given `accountId` must be the caller's own (else 404 `ACCOUNT_NOT_FOUND`, same as someone else's) and an active individual EUR account (else 422 `NO_EUR_ACCOUNT`). Without `accountId`: the oldest such account.
     The SCR-23 form sends `accountId` once the accounts have loaded: a "Pay from" list of these accounts with their available balances, defaulting to the one with the most money (the sell form's "Pay out to" defaults to the oldest, like the API). Without it, a user whose oldest account is empty couldn't buy at all.
  4. **Fresh price only:** a stale or missing price → 503 `PRICE_UNAVAILABLE`, nothing charged. A stale price is fine to *show* (ADR-I007), not to *trade* at.
  5. **SCA:** `IScaService.VerifyTotpAsync` → else 403 `INVALID_TOTP`.
  6. **Debit once:** `DebitAsync(account, [LedgerLine(amount, Withdrawal, "Investment: BTC")], reference: orderId)`. `CONCURRENT_UPDATE` is retried (3 attempts); other refusals (`INSUFFICIENT_FUNDS`, `ACCOUNT_NOT_ACTIVE`, …) → 422 with the Accounts code.
  7. **Save** the order and holding. If saving still fails after the retries → **refund** with `CreditAsync("Investment refund: BTC")` and 503 `INVESTING_FAILED`. If the refund fails too, it is logged as critical and audited; the ledger reference (order id) lets support find it.
- **No double buy:** a 2FA code works once, so a double-click or a resent request is refused with 403. No separate idempotency key is needed.
- **One writer per portfolio:** round-ups and buys save inside a transaction that first takes `pg_advisory_xact_lock(user)` (`PortfolioLock`). Writers of the same user wait in line instead of failing each other; other users are not blocked. The optimistic retries stay as a safety net.
- **Audit:** `INVESTMENT_BOUGHT`, `INVESTMENT_REFUNDED`, `INVESTMENT_REFUND_FAILED`. A failing audit log never undoes a buy.
- **Acceptance criteria** (tests in `ManualBuyServiceTests` and `InvestmentsApiTests`):
  - €100 of BTC at €40,000 → charged once with the order id as reference; 0.0025 BTC added; 201.
  - Same code twice → second request 403, charged once.
  - Wrong code → 403; not verified → 422; invalid input → 400; in all three nothing is charged, and in the 400/422 cases the code isn't even checked.
  - Only a stale price → 503, nothing charged, code not used.
  - Not enough money → 422 `INSUFFICIENT_FUNDS`, nothing bought.
  - Order can't be saved → money credited back, 503 `INVESTING_FAILED`.
  - Four buys of one user at once → all four saved, no units lost; six parallel round-ups → all six invested (10/10 repeated runs).

## Alternatives considered

| Option | Why not |
|---|---|
| No 2FA for buys | Spec §3.4: moving money out of an account needs SCA; other modules already do it. |
| Idempotency-Key header | A single-use 2FA code already makes every buy unique. |
| Reserve, then debit after saving | Two Accounts calls per buy and a reservation to clean up if the app stops; the refund covers the rare failure. |
| Trade at a stale price | The customer would buy at a price that may be hours old. |
| More optimistic retries | Still fails with enough parallel writers; the advisory lock removes the race instead. |

## Consequences

- Good:
  - A buy is confirmed like every other money movement and can't happen twice by accident.
  - A failed save never keeps the customer's money.
  - Round-ups and buys of one user can't lose units to a race.
- Bad / costs:
  - If the app stops between the debit and saving, the money is taken without an order (no refund ran). The ledger reference makes it findable, but not automatically.
  - Writes of one user's portfolio are serialized (fine: they take milliseconds).
- Follow-ups:
  - Selling: done in ADR-I010.
  - A reconciliation job: ledger entries with an investment reference but no order → refund.
