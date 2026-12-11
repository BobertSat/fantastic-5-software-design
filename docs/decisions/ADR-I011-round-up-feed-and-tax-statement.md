# ADR-I011: Round-up feed and tax CSV statement

- **Status:** Proposed
- **Date:** 2026-12-11
- **Area / owner:** Investments / member 5
- **Spec deviation:** Gap filled. SCR-23 and SCR-24 show these fields and the [ Export Tax CSV Statement ] button, but the spec gives no endpoint, columns or file format.

## Context

- Spec (`first-lab-assignment.pdf`):
  - SCR-24 "EDA Event Ledger": one line per card payment, e.g. "Round-Up: EUR 0.60 -> 0.0000075 BTC OK", and [ Export Tax CSV Statement ].
  - Table 8.6: [ Export CSV ] is bound to `Investment.executed_at` and "downloads compliant tax transaction report" as a file.
  - SCR-23: "Cumulative Round-Ups: EUR …" next to the total, and [ Adjust Allocation ], which changes the round-up split.
- `GET /api/investments/round-ups` (ADR-I007) already returns each round-up and its status, but not what it bought. Every invested round-up makes one order per asset of the split, with `source = RoundUp` and `source_transaction_id` = the card payment (ADR-I006).
- Orders are bought and sold at a price; a sale also has a cost basis, but the bank doesn't know the customer's tax rules (country, method, allowances).

## Decision

- **Feed:** each `RoundUpView` gets `orders: [{ asset, units, priceEur, amountEur }]`, the round-up orders with that payment's transaction id, sorted by asset. Empty while pending, skipped or failed. Loaded in one query for the whole page of round-ups.
- **Cumulative round-ups:** `PortfolioView.roundUpsInvestedEur` = the sum of the user's round-up **buy** orders. It counts what was later sold too: it says how much round-ups have put in, not what is still held (that is `investedEur`).
- **`GET /api/investments/statement?year=2026`** (signed in) → `200 text/csv; charset=utf-8`, `Content-Disposition: attachment; filename=euroglobe-investments-2026.csv`.
  - Without `year`: all orders, file `euroglobe-investments.csv`. `year` outside 2000–2100 → 400 `VALIDATION_FAILED` (`errors.year`).
  - The year is a calendar year in **UTC**, the same time as the stored `executed_at`.
  - Columns: `executed_at_utc,type,source,asset,units,price_eur,amount_eur,card_transaction_id`.
    - `executed_at_utc`: ISO 8601 with `Z`. `type`: `Buy`/`Sell`. `source`: `RoundUp`/`Manual`.
    - Numbers with a dot and no thousands separator; units and price with every stored digit but no trailing zeros; `amount_eur` with 2 decimals.
    - `card_transaction_id` only for round-ups.
  - RFC 4180: comma separated, CRLF line ends. All values are fixed (enum names, symbols, numbers, ids), so nothing needs quoting.
  - A UTF-8 byte order mark first, so Excel opens it correctly with a double-click.
  - Oldest first. Only the caller's own orders. Logic and formatting in `InvestmentStatement` (Investments module); the controller only returns the file.
- **No tax calculation.** The statement lists the transactions the customer (or their accountant) needs; gains per their country's rules are out of scope.
- **Frontend:**
  - Round-ups page: a "Bought" column ("€0.30 → 0.0000075 BTC" per asset), and "Export tax CSV statement" with a year choice (this year and the two before).
  - The download sends the login token, so it can't be a plain link: it is fetched, turned into a blob and saved with the name the API gives.
  - Investments page: "cumulative round-ups" next to the value and profit; the round-ups link is now "Adjust allocation and round-ups".
- **Acceptance criteria** (tests in `InvestmentServiceTests`, `InvestmentsApiTests`, `RoundUpsPage.test.tsx`, `InvestmentsPage.test.tsx`):
  - €0.60 split 50/50 BTC/SPY at 40 000 / 500 → the round-up lists 0.0000075 BTC and 0.0006 SPY, €0.30 each.
  - A skipped round-up lists nothing; another user's orders never show.
  - Two round-ups (€0.60 + €0.90), a manual buy and selling all the Bitcoin → cumulative round-ups still €1.50.
  - A buy at 00:59:59 UTC on 1 January is in the new year's statement; a buy an hour earlier in the old one; another user's orders are never in it.
  - A year without orders → only the header line. Year 1999 or 2101 → 400. Not signed in → 401.
  - The page downloads the file with the API's name and shows the API's error if it fails.

## Alternatives considered

| Option | Why not |
|---|---|
| A separate feed endpoint with its own rows | The round-ups list already has one row per payment; adding the orders to it keeps one source for the page. |
| Cumulative round-ups = cost basis of round-up units still held | Changes after every sale and needs per-lot tracking; the spec label means money put in. |
| Count the year in local time (Europe/Vilnius) | The server stores UTC and customers can be in any EU country; UTC says exactly which orders are in which file. |
| Semicolon-separated CSV for Excel in comma-decimal countries | Depends on the user's locale; RFC 4180 with a dot is what other software expects. |
| Calculate gains (FIFO, average cost) per sale | Tax rules differ by country; a wrong number in a "tax" file is worse than none. |
| A plain `<a href>` to the endpoint | The browser wouldn't send the Bearer token, so it would get 401. |

## Consequences

- Good:
  - SCR-23 and SCR-24 now show the spec's figures, and the export works.
  - No new tables or migrations; everything comes from existing orders.
- Bad / costs:
  - The statement has no gain or loss column; the customer still has to work that out.
  - The feed has no merchant name (SCR-24 shows "Caffeine VNO"): `PaymentCompleted` doesn't carry it (ADR-I006).
- Follow-ups:
  - Merchant name in the feed if the Cards module adds it to `PaymentCompleted`.
