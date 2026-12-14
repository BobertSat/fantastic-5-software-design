# ADR-I012: EUR/USD display rate for the dashboard header

- **Status:** Proposed
- **Date:** 2026-12-11
- **Area / owner:** Investments / member 5
- **Spec deviation:** Gap filled. SCR-05's header shows "[EUR/USD: 1.08]", but the spec doesn't say where the rate comes from.

## Context

- Spec (`first-lab-assignment.pdf`) SCR-05: `EuroGlobe Bank [Notification: 2] [EUR/USD: 1.08] (User: Jonas)`.
- Investments already fetches the European Central Bank's reference rates through the Frankfurter API to price the S&P 500 ETF in EUR (`IFxRateSource`, ADR-I005). It has no timeout of its own and no fallback, and nothing outside Investments can use it.
- Market prices already have a pattern for an API that is slow or down: a 3 s timeout and the last known value, marked stale (ADR-I003).
- The ECB publishes once a working day, but the dashboard is loaded on every visit.

## Decision

- **Contract `IExchangeRateService.GetRateAsync(base, quote)`** in `EuroGlobe.Contracts` → `ExchangeRate(Base, Quote, Rate, AsOf, IsStale)`, with 1 `Base` = `Rate` `Quote`. It is for **display only**, not for converting money in payments.
- **`ExchangeRateService`** (Investments), on top of `IFxRateSource`:
  - a rate fetched less than **1 hour** ago is reused, so the dashboard doesn't call the API on every visit;
  - otherwise it is fetched with a **3 s** timeout (the same as prices);
  - if the API fails or is slow, the last known rate is returned with `IsStale = true`, for up to **24 hours** (the same as prices);
  - after that, or when no rate is known yet, it throws and the dashboard leaves the rate out (`unavailable: ["exchange rate"]`, ADR-D001);
  - cancellation by the caller is passed on, not turned into a stale rate.
- **Cache:** one in-memory `ExchangeRateCache` for the whole app (singleton). No database: a restart just fetches again.
- **Frontend:** the dashboard header shows `EUR/USD: 1.0842` (4 decimals, like the ECB), with "last known rate" when stale; the tooltip says it is the ECB reference rate and from when.
- **Acceptance criteria** (tests in `ExchangeRateServiceTests`, `DashboardServiceTests`, `DashboardPage.test.tsx`):
  - First call → fetched, not stale, currencies in upper case.
  - Again after 59 minutes → the same rate, no second API call; after 1 hour → fetched again.
  - API fails or hangs past the timeout → the last rate, stale. Nothing known, or older than 24 hours → error.
  - Caller cancels → cancellation, not a stale rate.
  - API tests never call the real ECB API (a fake rate service is registered).

## Alternatives considered

| Option | Why not |
|---|---|
| The frontend calls a public rate API itself | Another origin for the browser to reach, and no fallback or cache. |
| A hard-coded 1.08 | The spec's number is an example; a fixed rate would be wrong the next day. |
| Store rates in the database | Not needed for a display value; the cache refills itself after a restart. |
| Fetch on every dashboard load | One external call per visit for a number that changes once a day. |

## Consequences

- Good:
  - The header shows a real ECB rate, and a down API costs at most 3 s once an hour, then the last known rate.
  - Other modules can show rates through the contract without depending on Investments.
- Bad / costs:
  - Each app instance has its own cache; with several instances they may briefly show different rates.
- Follow-ups:
  - None planned.
