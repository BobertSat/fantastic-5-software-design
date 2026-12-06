# ADR-I009: Portfolio history from daily snapshots

- **Status:** Proposed
- **Date:** 2026-12-05
- **Area / owner:** Investments / member 5
- **Spec deviation:** Gap filled. SCR-23 shows how the portfolio performs over time, but the spec doesn't say how history is kept.

## Context

- Spec (`first-lab-assignment.pdf`): SCR-23 shows the portfolio's value and yield; investment analytics are part of the module (§6.9).
- Prices are fetched live (ADR-I003, ADR-I005). Past values can't be recomputed later: the free APIs we use have no reliable history for every asset, and replaying every order against old prices would be slow.
- `PortfolioSnapshot` and the `portfolio_snapshots` table (unique per user and day) already exist (ADR-I004).
- The shared scheduler (ADR-J001) runs `IRecurringJob`s once per due time with a lock, records each run, and lets the demo run a job now (`POST /api/admin/jobs/{name}/run`).

## Decision

- **`PortfolioSnapshotJob`** (`investment-snapshots`), daily at **22:00 UTC** (midnight in Vilnius in winter): for each portfolio, stores today's `ValueEur` (units × current price) and `InvestedEur`.
  - **Idempotent:** users who already have today's snapshot drop out of the query, so a re-run or a caught-up run adds nothing (plus the unique index as a safety net).
  - **One price call per asset per run**, cached for the run, not per user.
  - A **stale** price is used (the best known value for the day); a **missing** price skips that user (`ReportFailed`), because a wrong point is worse than a gap.
  - Empty portfolios (everything sold) are skipped without failing. Batches of 100.
  - Registered only with a database, like the round-up subscriber.
- **`GET /api/investments/performance?days=30`** (1–365): one point per day with value, invested, profit and yield %, plus a summary:
  - `netInvestedEur` = invested at the end − invested at the start (new money put in);
  - **`gainEur` = end value − start value − net invested**: what the *market* did, so a €50 buy doesn't look like a €50 gain;
  - `gainPercent` = gain ÷ (start value + net invested).
- **Acceptance criteria** (tests in `PortfolioSnapshotJobTests`, `InvestmentServiceTests`, `InvestmentsApiTests`):
  - 0.0025 BTC bought for €100, BTC now €50,000 → today's snapshot €125 value, €100 invested.
  - Run twice the same day → still one snapshot per user; the next day → a second point.
  - SPY price missing → that user skipped and counted as failed, everyone else saved; BTC priced once per run.
  - 105 users (more than one batch) → 105 snapshots.
  - €100 → €110, then €50 more invested and worth €160 → gain €10 (6.67 %), not €60.
  - Buy through the API, run the job through the admin endpoint, `/performance` shows the point.

## Alternatives considered

| Option | Why not |
|---|---|
| Recompute history from orders and historical prices | Needs a historical price API for every asset; slow for long periods. |
| Snapshot on every order / round-up | No point on days without activity, so a market move would be invisible. |
| Snapshot hourly | 24× the rows and price calls for a chart that shows days. |
| Gain = end value − start value | Counts the customer's own new money as profit. |

## Consequences

- Good:
  - The chart costs one query; no price calls when the user opens it.
  - The job is safe to re-run and cheap on the price APIs.
- Bad / costs:
  - History starts on the day the job first runs; days when the app was down or a price was missing have no point.
  - The value is the price at 22:00 UTC, not an official closing price.
- Follow-ups:
  - ~~Dashboard summary for the Dashboard module (member 5).~~ Done: `IInvestmentSummaryService` (ADR-D001).
