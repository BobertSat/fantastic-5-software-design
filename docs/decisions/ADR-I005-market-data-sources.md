# ADR-I005: Market data from CoinGecko, Yahoo Finance and the ECB rate

- **Status:** Proposed
- **Date:** 2026-12-05
- **Area / owner:** Investments / member 5
- **Spec deviation:** Gap filled (the spec names no price provider)

## Context

- Spec (`first-lab-assignment.pdf`): round-ups are invested in Bitcoin and an S&P 500 ETF at market prices, but no provider is named.
- Our evaluation (`Evaluation.pdf`, criterion 8, Weak): external services, including "asset prices", are neither defined nor marked as mocked.
- Our commitment (`EuroGlobe Bank Implementation.pdf`): asset prices "will be fetched from public market data APIs, with the last known price used if the API is unavailable" (the fallback is ADR-I003).
- ADR-I002 planned CoinGecko for crypto and **Stooq** for ETFs. Checked on 2026-12-05: Stooq's CSV link now returns 404 and its download page asks the browser to solve a JavaScript proof-of-work check, so a server can't use it.
- SPY trades in USD; our money is in EUR.

## Decision

- **Bitcoin: CoinGecko** `GET simple/price?ids=bitcoin&vs_currencies=eur`, already in EUR. Free without a key; an optional free demo key raises the rate limit.
- **S&P 500 ETF (SPY): Yahoo Finance** `GET v8/finance/chart/SPY?range=1d&interval=1d`, `meta.regularMarketPrice` in `meta.currency` (USD). No key; it refuses requests without a User-Agent (429), so every client sends `EuroGlobe/1.0 (university project)`.
- **USD→EUR: Frankfurter** `GET latest?from=USD&to=EUR`, the European Central Bank's daily reference rate. No key. The EUR price is rounded to 8 decimals (`numeric(19,8)`, ADR-I004).
- Each is an `IPriceSource` / `IFxRateSource` with a typed `HttpClient` (ADR-I002 Strategy). A bad status, non-JSON or a missing/non-positive number throws `MarketDataException`; `MarketPriceService` then falls back to the last known price (ADR-I003). Unit tests use a stub handler and never call the real APIs.
- **Configuration** `Investments:MarketData` (base URLs). Validated at startup: absolute **HTTPS** URLs ending in `/`.
- **Secrets:**
  - `CoinGeckoApiKey` is the only secret, and it is optional. It is **never** in `appsettings.json` or any committed file. Set it locally with the environment variable `Investments__MarketData__CoinGeckoApiKey` (or the git-ignored `appsettings.Development.json`), the same way as `Identity__Jwt__SigningKey` (ADR-S002).
  - It is sent only to CoinGecko, only over HTTPS, and only as the `x-cg-demo-api-key` header: never in a URL, so it can't end up in an error message or an access log.
  - The CoinGecko client's request logging redacts all header values.

## Alternatives considered

| Option | Why not |
|---|---|
| Stooq (ADR-I002's plan) | No longer usable from a server (see Context). |
| Alpha Vantage, Twelve Data, Finnhub | Need a registered API key for every developer and have tight free limits. |
| CoinGecko for SPY too | It has no stock or ETF prices. |
| Fixed mock prices | The implementation proposal promised real market data. |
| Yahoo's EUR-listed S&P 500 ETF instead of USD SPY + conversion | Changes the asset the spec names; the conversion is one small call. |

## Consequences

- Good: real prices with no keys needed; every source can be swapped through one interface; nothing secret in the repository; a provider outage only makes prices stale (ADR-I003), never fails a payment (ADR-I001).
- Bad / costs:
  - Yahoo's chart endpoint is unofficial and can change or block us. The fallback covers short outages; a change needs a new `IPriceSource`.
  - Free rate limits apply: CoinGecko allows about 30 calls a minute without a key.
- Follow-ups:
  - A price-refresh job, so a round-up can use a recent stored price instead of one call per payment.
  - Cache the FX rate for the day.
