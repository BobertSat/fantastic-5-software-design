# ADR-I007: Investments API for the overview and round-up settings

- **Status:** Proposed
- **Date:** 2026-12-05
- **Area / owner:** Investments / member 5
- **Spec deviation:** Gap filled. The spec has screens SCR-21 (round-up settings on the card screen), SCR-23 (investments) and SCR-24 (the round-up event feed) but no endpoints for them.

## Context

- Spec (`first-lab-assignment.pdf`): SCR-21 shows the round-up settings (on/off, multiplier, asset), SCR-23 the portfolio (holdings, value, profit) with [ Adjust Allocation ], and SCR-24 a feed of the round-ups and what they bought. No REST endpoints or error codes are given.
- ADR-I006: round-ups are opt-in, so a user needs a way to turn them on. Until now the tests wrote the settings row straight into the database.
- Other modules: the signed-in user comes from `ICurrentUser` (ADR-S001) and a missing user is mapped to 401 by the controller. Vaults returns RFC 7807 problems with a machine-readable `code` (ADR-M018).
- A price can be stale or missing (ADR-I003). The overview must still load when one price API is down.

## Decision

- **`IInvestmentService`** (Investments module) holds all the logic; **`InvestmentsController`** (`/api/investments`) only maps the current user and HTTP.

  | Method | Route | Sign-in | Returns |
  |---|---|---|---|
  | GET | `/assets` | No (public market data) | Each asset with its current price, or `price: null` |
  | GET | `/round-up-settings` | Yes | The user's settings; never saved → off, 1×, 100 % BTC |
  | PUT | `/round-up-settings` | Yes | Saves `{ enabled, multiplier, allocations: [{ asset, percent }] }` |
  | GET | `/portfolio` | Yes | Invested, value, profit, profit %, per-holding values and allocation % |
  | GET | `/orders?take=50` | Yes | Newest orders first |
  | GET | `/round-ups?take=50` | Yes | Every round-up and its status/reason (ADR-I006); what it bought per asset since ADR-I011 |

- **Only the caller's own data:** the user id always comes from `ICurrentUser`, never from the URL or body.
- **Settings rules:**
  - multiplier 1–10;
  - 1–10 allocations, each a catalog asset, percent > 0 and ≤ 100 with at most 2 decimals, no asset twice, total exactly 100;
  - **turning round-ups on needs a KYC-verified user** (`IKycStatusService`), because the bank then invests their money. Turning them off is always allowed.
  - The save is an upsert. Two first saves at once both insert; the loser gets the unique-key error and is applied to the winner's row.
- **Missing prices:** a holding without a price has `price`, `valueEur`, `profitEur`, `profitPercent` and `allocationPercent` = `null`, and the portfolio has `pricesComplete: false`. Profit is computed over the priced holdings only, so a missing price never looks like a loss. A stale price is returned with `isStale: true`.
- **Errors** (`application/problem+json` with `code`, same shape as Vaults):
  - 400 `VALIDATION_FAILED` with `errors.<field>` (e.g. `multiplier`, `allocations[0].percent`, `take`), also for a malformed body;
  - 401 when nobody is signed in;
  - 422 `KYC_NOT_VERIFIED`.
- **Acceptance criteria** (tests in `InvestmentServiceTests` and `InvestmentsApiTests`):
  - Settings never saved → off; PUT then GET returns what was saved; one row per user even with parallel saves.
  - Turning on without KYC → 422 and nothing saved; turning off without KYC → saved.
  - Each invalid input → 400 naming the field.
  - €0.60 of BTC bought at 40 000, price now 50 000 → value €0.75, profit €0.15 (25 %).
  - One price missing → that holding has no value, `pricesComplete: false`, the rest still shown.
  - Another user's orders and round-ups are never returned.
  - The card round-up end-to-end test now turns round-ups on through `PUT /round-up-settings`.

## Alternatives considered

| Option | Why not |
|---|---|
| Settings per card (suggested on PR #29) | `PaymentCompleted` has no card id; one setting per user until it does. |
| Fail the whole portfolio when a price is missing | One API being down would hide the user's whole portfolio. |
| Count an unpriced holding as worth €0 | Shows a fake 100 % loss. |
| Let anyone turn round-ups on and fail later at the debit | Accounts would reject every round-up with `KYC_NOT_VERIFIED`; refusing early tells the user why. |
| Paging with cursors | The lists are short; `take` (1–200) is enough for the course. |

## Consequences

- Good:
  - SCR-23 and SCR-24 have a real backend, and round-ups can be turned on without touching the database.
  - Every error has a stable code the frontend can rely on.
  - The overview keeps working when a price API is down.
- Bad / costs:
  - One price call per asset per overview request; there is no price cache yet.
  - `take` without paging: older items beyond 200 can't be listed yet.
- Follow-ups:
  - ~~Manual buys (`POST /api/investments/orders`) with KYC, 2FA and a fresh price.~~ Done in ADR-I008.
  - ~~Portfolio history and performance (daily snapshots).~~ Done in ADR-I009.
  - Dashboard summary for member 5's dashboard module.
