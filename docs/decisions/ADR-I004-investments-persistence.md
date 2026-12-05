# ADR-I004: Investments data in PostgreSQL

- **Status:** Proposed
- **Date:** 2026-12-05
- **Area / owner:** Investments / member 5
- **Spec deviation:** Gap filled. The spec's data model (Fig. 15) and `euroglobe.sql` have no investment tables, so we define them.

## Context

- Spec (`first-lab-assignment.pdf`): the Must "Automated micro-investments" and the Should "Investment analytics dashboard" need portfolios, holdings and a price history, but Fig. 15 and `euroglobe.sql` have no table for them.
- Our evaluation (`Evaluation.pdf`, criterion 7, Weak): the SQL file has "no investments"; criterion 8: the "investment portfolio (referenced in section 10 but not defined)".
- Our commitment (`EuroGlobe Bank Implementation.pdf`): the last known price is used when the market API is down (ADR-I003), and the dashboard shows portfolio value, allocation per asset and a historical performance chart.
- ADR-M001: one DbContext and one PostgreSQL schema per module. ADR-J005: the API must still start without a database.
- Until now everything lived in memory. The round-up de-duplication in `InvestmentPortfolio` (review on PR #13) is an in-memory set, which is empty again after a restart.

## Decision

- **Schema `investments`** (`InvestmentsDbContext`, own migrations history table, snake_case, `uuid` ids, `timestamptz`). No foreign keys to other schemas; we keep only the user id (ADR-M001).

  | Table | What it holds | Keys and indexes |
  |---|---|---|
  | `portfolios` | One portfolio per user | unique `user_id` |
  | `holdings` | Units and cost of one asset in a portfolio | unique (`portfolio_id`, `asset_symbol`); `xmin` row version |
  | `orders` | Every buy: amount, price, units, `RoundUp` or `Manual`, the payment's transaction id | unique (`source_transaction_id`, `asset_symbol`); (`user_id`, `executed_at`) |
  | `round_up_settings` | On/off, multiplier, allocation per asset | key `user_id`; allocations as one `jsonb` column |
  | `portfolio_snapshots` | Value and invested amount per user per day (history chart) | unique (`user_id`, `date`) |
  | `price_quotes` | Every fetched price | (`asset_symbol`, `fetched_at`) |

- **Number types:** euro amounts `numeric(19,2)` like the other modules; prices `numeric(19,8)` (a USD price converted to EUR has more decimals); units `numeric(28,10)` (0.60 EUR of Bitcoin is about 0.000007 BTC, and `InvestmentOrder` rounds units to 10 decimals).
- **A replayed round-up is stopped by the database.** The unique (`source_transaction_id`, `asset_symbol`) index on `orders` rejects a second order for the same payment and asset, even after a restart. The in-memory check in `InvestmentPortfolio` stays as a first, cheap guard. PostgreSQL treats NULLs as distinct, so manual orders (no transaction id) are not affected. The round-up handler (ADR-I006) saves the order and the holding in one `SaveChanges`, so a rejected replay changes nothing.
- **Parallel round-ups of one user:** `xmin` on `holdings` makes the second of two parallel updates fail (`DbUpdateConcurrencyException`) instead of losing units, and the unique (`portfolio_id`, `asset_symbol`) index stops two "first BTC holding" inserts. The caller retries.
- **Round-up settings are per user, not per card.** `PaymentCompleted` has no card id, so the handler could not find a per-card setting. (On PR #29 the cards owner suggested keying by card id; that can be added later as an optional override.)
- **Last known prices are stored**, so the ADR-I003 fallback also works right after a restart. Without `ConnectionStrings:EuroGlobe` the module keeps prices in memory (`InMemoryPriceQuoteStore`), so prices still work for teammates without Docker; everything else needs the database and fails only when used, like the Vaults module.
- Apply the migration with:
  `dotnet ef database update --project src/EuroGlobe.Investments --startup-project src/EuroGlobe.Api --context InvestmentsDbContext`

## Alternatives considered

| Option | Why not |
|---|---|
| Keep everything in memory | Holdings and the round-up de-duplication would be lost on restart; a replayed event could invest twice. |
| Only the in-memory de-duplication from PR #13 | It works only while the same portfolio object is in memory. |
| Allocations as a separate table | They are always read and replaced as a whole; one `jsonb` column is simpler. |
| Keep only the latest price per asset | The full history costs little and can feed the performance chart. |
| In-memory fallback for every table (like Accounts) | A second implementation of every query to maintain; Vaults shows that failing only when used is enough. |

## Consequences

- Good: portfolios, orders and prices survive restarts; a replayed `PaymentCompleted` can't buy twice; parallel round-ups can't lose units.
- Bad / costs: one more migration per developer database; callers must retry on a concurrency conflict.
- Follow-ups:
  - ~~Round-up handler: claim the payment before the debit, so the account is not charged twice either.~~ Done (ADR-I006).
  - A daily snapshot job for the history chart.
