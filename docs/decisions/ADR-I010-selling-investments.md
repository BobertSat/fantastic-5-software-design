# ADR-I010: Selling investments from the app

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Investments / member 5
- **Spec deviation:** Gap filled. SCR-23 has a [ Liquidate Assets ] button, but the spec gives no endpoint or rules for it (the implementation plan only mentions buying). Without it, money put into investments could never come back to the account.

## Context

- ADR-I008 added buying and listed selling as a follow-up: it needs money credited back to the account and the same per-user lock.
- `Holding.Sell` / `InvestmentPortfolio.Sell` already existed (cost basis reduced in proportion), but nothing used them.
- `IAccountService.CreditAsync(account, amount, description)` already exists (used for buy refunds), so Accounts needs no change. It has no idempotency reference.
- Investments and Accounts have separate database contexts (ADR-M001): the sale and the payout can't be one transaction.
- Prices: only a fresh price may be traded at (ADR-I008); a stale one is for display only (ADR-I003).

## Decision

- **`POST /api/investments/sales`** `{ asset, units?, all?, totpCode, accountId? }` → **201** with the order (`"side": "Sell"`, `amountEur` = EUR paid out). Logic in `IManualSellService`.
- **Units, not euros.** The customer sells a number of units, or `all: true` for the whole holding (including units a round-up added meanwhile). A EUR amount would need the price at the server to match the one on screen, and would leave tiny remainders.
- **Steps** (cheap checks first, so a wrong request doesn't use up the user's code):
  1. Validate: a catalog asset; units > 0 with at most 10 decimals, unless `all`; a code is given → else 400 `VALIDATION_FAILED` naming the field.
  2. KYC-verified → else 422 `KYC_NOT_VERIFIED`. Account: same rules as buying (own active individual EUR account; 404 `ACCOUNT_NOT_FOUND` / 422 `NO_EUR_ACCOUNT`).
  3. Owns the asset → else 422 `NOTHING_TO_SELL`; owns enough → else 422 `INSUFFICIENT_UNITS`.
  4. Fresh price → else 503 `PRICE_UNAVAILABLE`. Payout = units × price **rounded down** to whole cents (the bank never pays more than the units are worth); under 0.01 EUR → 422 `SALE_TOO_SMALL`.
  5. **SCA:** `IScaService.VerifyTotpAsync` → else 403 `INVALID_TOTP`.
  6. **Units first:** under `PortfolioLock` (ADR-I008) the holding is checked again, the units are taken out and the sell order is saved in one transaction. Saving fails → 503 `SELLING_FAILED`, nothing sold, nothing paid.
  7. **Then pay out:** `CreditAsync(account, payout, "Investment sale: BTC")`. If that fails, the sale is **undone** (units and cost basis put back, order deleted) and 503 `SELLING_FAILED`. If the undo fails too, it is logged as critical and audited (`INVESTMENT_SALE_PAYOUT_FAILED` with the order id and amount owed) for support.
- **Order side:** `orders.side` (`Buy` / `Sell`); the migration marks all existing orders as `Buy`. The order list returns both.
- **Shared rules:** buying and selling use the same `TradeSupport` (asset lookup, KYC, account choice, fresh price, SCA, audit), so the rules can't drift apart.
- **Audit:** `INVESTMENT_SOLD`, `INVESTMENT_SALE_UNDONE`, `INVESTMENT_SALE_PAYOUT_FAILED`. A failing audit log never undoes a sale.
- **Performance after sales (ADR-I009):** each daily snapshot also stores `net_invested_eur` = all buys minus all sale payouts so far. The period's gain is the value change minus the change in that amount, so profit taken by a sale counts as gain. The cost basis (`invested_eur`) still drives the chart's "invested" line and the yield. The gain percentage is relative to the start value plus money added; money taken out doesn't shrink that base. Migration `AddSnapshotNetInvested` fills old snapshots from the orders before each day's 22:00 UTC run.
- **Acceptance criteria** (tests in `ManualSellServiceTests` and `InvestmentsApiTests`):
  - 0.001 of 0.0025 BTC (bought for €100) at €50,000 → €50.00 paid out once; 0.0015 BTC and €60 cost basis left; 201.
  - `all: true` → the whole holding sold, the portfolio shows no holding.
  - More than owned / nothing owned / worth under a cent / stale price → refused before the code is checked; nothing sold or paid.
  - Wrong code → 403; same code twice → sold once.
  - Two sales of most of the holding at the same moment → one succeeds, the other 422 `INSUFFICIENT_UNITS`.
  - Payout fails → units and cost basis back exactly, no sell order left, 503.

## Alternatives considered

| Option | Why not |
|---|---|
| Sell a EUR amount | The price can move between screen and server; the units sold would differ from what the customer saw and leave remainders. |
| Pay out first, then take the units | If taking the units then failed, the money would have to be taken back from an account the customer may already have spent from. Putting units back is always possible. |
| Reserve in Accounts, then confirm | Needs new Accounts operations (another member's module) for a rare failure the undo already covers. |
| Pay out at a stale price | The bank could pay far more (or less) than the units are worth. |

## Consequences

- Good:
  - Investment money can come back to the account, confirmed like every other money movement.
  - A failed payout never loses the customer's units.
  - No change to Accounts or any other module.
- Bad / costs:
  - If the app stops between saving the sale and the payout, the units are gone without payment. The audit entry `INVESTMENT_SOLD` is not written, but the sell order (with amount and time) is; support can find it, not automatically.
  - Selling everything ends the chart (an empty portfolio gets no snapshot, ADR-I009), so the gain of the last days before such a sale isn't shown.
- Follow-ups:
  - A reconciliation job for sell orders without a matching credit (together with the one from ADR-I008). It needs a way to find ledger entries by reference in Accounts, which is another member's module.
  - Frontend: a "Sell" action on the investments screen (SCR-23): #52.
