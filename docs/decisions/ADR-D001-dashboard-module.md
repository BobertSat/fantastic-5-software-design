# ADR-D001: Dashboard module for SCR-05 and the yield estimate

- **Status:** Proposed
- **Date:** 2026-12-05
- **Area / owner:** Dashboard / member 5
- **Spec deviation:** Gap filled. SCR-05 exists but has no endpoint; our implementation plan promises an investment analytics dashboard with a yield estimate.

## Context

- Spec (`first-lab-assignment.pdf`) SCR-05: the customer's home screen with a "composite liquid balance" over their accounts (ADR-A005) and their products. Investment failures must not affect the rest of the bank (§3.3).
- Our evaluation (`Evaluation.pdf`, criterion 7): "dashboard / account list" is one of the use cases without an endpoint.
- Our implementation plan (`EuroGlobe Bank Implementation.pdf`, Should Have): "Investment analytics dashboard: portfolio value, allocation per asset, historical performance chart and yield estimate based on market prices." Value, allocation and history exist in Investments (ADR-I007, ADR-I009); the yield estimate does not.
- `EuroGlobe.Dashboard` was an empty project (PR #9). Modules talk only through `EuroGlobe.Contracts` (ADR-I001, ADR-M001). Accounts already offers `IAccountService.GetAccountsAsync`.

## Decision

- **`GET /api/dashboard`** (signed-in user) returns one SCR-05 response:
  - `accounts`: every account, and **totals per currency** over all accounts that aren't closed (individual and group);
  - `investments`: value, invested, profit, `pricesComplete`, whether round-ups are on, `roundUpsInvestedEur` (SCR-05 "Total Saved via Round-Ups", ADR-I011), allocation per asset, the last 90 days of history, and a **yield estimate**;
  - `unavailable`: the sections that could not be loaded.
- **Only contracts:** the Dashboard project references `EuroGlobe.Contracts` and nothing else. A new contract **`IInvestmentSummaryService`** (implemented by Investments from its existing reads) gives the investments part; Accounts is read through `IAccountService`. The Dashboard has no database.
- **Fault isolation:** each section is loaded in its own guard and **each contract is resolved inside that guard**, so a module that fails, or can't even be created (e.g. no database), only blanks its own section. The response is still 200. Cancellation is not hidden.
- **Yield estimate** (`YieldEstimator`), from the history:
  - period return = (end value − start value − money added meanwhile) ÷ (start value + money added);
  - yearly = (1 + period return)^(365 ÷ days) − 1, capped at +10 000 %; −100 % at most;
  - projected value in a year = today's value × (1 + yearly);
  - **only with at least 30 days of history**, otherwise `null`: a week of crypto prices would give absurd yearly numbers.
  - It is an extrapolation of past market prices, not a forecast; the UI should say so.
- **Acceptance criteria** (tests in `EuroGlobe.Dashboard.Tests` and `InvestmentSummaryServiceTests`):
  - EUR €100 + group €50 + USD $20 + a closed account → totals EUR 150 and USD 20; the closed account is listed but not counted.
  - +10 % over a year → 10 %/year; +1 % in 30 days → 12.87 %/year; €50 added and nothing else changed → 0 %.
  - Fewer than 30 days → no estimate.
  - Investments down (or not even creatable) → accounts still shown, `unavailable: ["investments"]`, HTTP 200; and the other way round.
  - Real app without a database → 200 with `investments` unavailable.

## Alternatives considered

| Option | Why not |
|---|---|
| The frontend calls each module's endpoints itself | Several round trips for the first screen; every failure handled in the UI. |
| Dashboard reads the other modules' databases | Breaks module isolation (ADR-M001); the dashboard would break on every schema change. |
| Fail the whole dashboard when one module fails | Spec §3.3; a price API or investments problem would hide the customer's balance. |
| Add mortgages, leasing and vaults now | Those modules have no contract for a user's summary yet; adding one means changing teammates' modules. Easy to add later as more sections. |
| Simple (not compounded) yearly yield | Underestimates long periods and overestimates short ones compared with what a customer sees on a bank statement. |

## Consequences

- Good:
  - SCR-05 loads in one call and survives a failing module.
  - The "investment analytics dashboard" from the plan is complete: value, allocation, history and yield estimate.
  - The Dashboard can be tested without Docker; it depends on two small interfaces.
- Bad / costs:
  - No yield estimate until 30 days of snapshots exist (in the demo: advance the simulated clock and run the snapshot job).
  - One more contract in `EuroGlobe.Contracts` to keep stable.
- Follow-ups:
  - Mortgage, leasing and vault sections once their owners add summary contracts.
  - Recent activity (needs a ledger-history contract from Accounts).
