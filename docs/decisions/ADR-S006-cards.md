# ADR-S006: Card issuance, the card State machine and the payment authorisation for the Payments module

- **Status:** Proposed
- **Date:** 2026-12-04
- **Area / owner:** Identity & Security (cards) / member 1; used by Payments / member 2
- **Spec deviation:** Yes (status names, debit only, response shape), plus gaps filled

## Context

- Spec (`first-lab-assignment.pdf`):
  - §2.1 Must 7: "Lifecycle administration for both physical and virtual debit/credit cards, including PIN management, spending limits, and temporary freeze capabilities."
  - §5.1: the IdentityModule handles "card issuance".
  - SCR-21 / Table 8.6: "DEBIT ..5592 | Jonas Kazlauskas | Status: ACTIVE | Limit: EUR 1,500/day", "[ Freeze Card (Instant Lock) ]" toggles ACTIVE and FROZEN, "[ Change Card PIN via SCA ]".
  - §9.3: `POST /api/cards { account_id, type: "virtual", daily_limit: 500 }` → `201 { card_id, status: "active", masked: "****4421" }`.
  - §11.1: "Card management: State, Observer, Strategy … Card, CardLimit"; "Card frozen? Payments rejected; account stays active"; "KYC incomplete? … cards … return 422".
  - Fig. 15 has no card table.
- `euroglobe.sql` `cards`: `user_id, account_id, card_number_masked VARCHAR(19), expiry_date, status ENUM('ACTIVE','BLOCKED','CANCELLED')`.
- Our commitments (`EuroGlobe Bank Implementation.pdf`): "virtual and physical card issuance (physical cards are not actually produced), daily spending limits, freeze/unfreeze and PIN change."
- `ICardService.ValidateForPaymentAsync(cardId, amount)` (Contracts) is called by member 2's `CardPaymentService` before it debits the account. Until now nothing implemented it.

## Decision

**Data** (table `identity.cards`, same schema as users since the spec puts cards in the IdentityModule):

| Spec / SQL | Ours | Why |
|---|---|---|
| SQL `id INT` | `uuid` (UUIDv7) | ADR-M003 |
| `user_id`, `account_id` | same; `user_id` has a foreign key to `identity.users`, `account_id` none | ADR-M001 |
| `card_number_masked VARCHAR(19)` | `masked_number`, e.g. `****4421` | The full number is **never stored**; it is shown once in the issuance response. |
| `expiry_date` | same | End of the month, three years after issuance. |
| `status ACTIVE/BLOCKED/CANCELLED` | `Active` / `Frozen` / `Cancelled` | SCR-21 and Table 8.6 call it FROZEN; "blocked" sounds like the bank did it. |
| not in SQL | `type` (`Virtual`/`Physical`), `holder_name`, `daily_limit`, `spending_day` + `spent_on_day`, `pin_hash`, `created_at` | From §9.3, SCR-21 and Must 7. `CardLimit` (§11.1) is these columns, not a separate table. |

**Debit cards only.** Must 7 mentions credit cards, but our proposal only commits to virtual and physical cards, and credit needs credit lines and billing nobody designs. Every card pays from its account.

**State pattern** (§11.1). `CardState` with one class per status decides what is allowed:

| From | freeze | unfreeze | cancel | limit / PIN change | payments |
|---|---|---|---|---|---|
| Active | → Frozen | 409 | → Cancelled | yes | yes |
| Frozen | 409 | → Active | → Cancelled | yes | declined `CARD_FROZEN` |
| Cancelled | 409 | 409 | 409 | 409 | declined `CARD_CANCELLED` |

**Endpoints** (all for the signed-in owner; another user's card is 403, an unknown one 404):

| Endpoint | Notes |
|---|---|
| `POST /api/cards { accountId, type, dailyLimit?, pin? }` | KYC must be Verified (422 `KYC_NOT_VERIFIED`); the account must be the caller's own (403) and active (422 `ACCOUNT_NOT_ACTIVE`). Default limit 1,500 (SCR-21), max 10,000. A physical card needs a 4-digit PIN; a virtual card has none. Response `201 { card, cardNumber }`. |
| `GET /api/cards`, `GET /api/cards/{id}` | Includes `spentToday`. |
| `POST /api/cards/{id}/freeze` / `unfreeze` / `cancel` | No 2FA: freezing must be instant. |
| `PUT /api/cards/{id}/limit { dailyLimit, totpCode? }` | Lowering: no code. Raising: 2FA code (§3.4 high-risk change), else 422 `SCA_FAILED`. |
| `POST /api/cards/{id}/pin { newPin, totpCode }` | SCR-21 "via SCA": 2FA code required. Physical cards only (422 `CARD_HAS_NO_PIN`). |

PIN rules: 4 digits, not all the same, not a straight run (1234, 9876). PINs are hashed like passwords.

**Payment authorisation (`ICardService`).** `ValidateForPaymentAsync(cardId, amount)` locks the card row (`SELECT ... FOR UPDATE`), then declines with a reason code, or approves and **reserves the amount against today's limit**, like a real card authorisation:

| Reason | When |
|---|---|
| `CARD_NOT_FOUND` | unknown card (account and user ids are empty) |
| `INVALID_AMOUNT` | amount ≤ 0 |
| `CARD_FROZEN`, `CARD_CANCELLED` | from the state |
| `CARD_EXPIRED` | past `expiry_date` |
| `DAILY_LIMIT_EXCEEDED` | spent today + amount > daily limit |

Declines are written to the audit log (`CARD_PAYMENT_DECLINED`). The row lock makes parallel payments on one card queue up, so they can never exceed the limit together. "Today" is the **calendar day in Vilnius** from `IClock`, so the limit resets at local midnight and the demo can move time forward.

**Releasing a reservation.** If the debit fails after an approved check, the reserved amount should be given back. `ICardService` gets an optional `ReleaseAsync(cardId, amount)` with a default implementation that does nothing, so existing implementations and test fakes keep compiling. `CardPaymentService` doesn't call it yet.

**Audit:** `CARD_ISSUED`, `CARD_FROZEN`, `CARD_UNFROZEN`, `CARD_CANCELLED`, `CARD_LIMIT_CHANGED`, `CARD_PIN_CHANGED`, `CARD_PAYMENT_DECLINED`.

## Alternatives considered

| Option | Why not |
|---|---|
| **Store the full card number** | Not needed (payments use the card id), and it would put us in PCI-DSS territory. |
| **Check the limit without reserving** | Two payments checked at the same moment would both pass and together exceed the limit. |
| **Count spending from Payments' `PaymentCompleted` event** | The event has no card id, and it arrives after the debit, so the limit could be exceeded in between. |
| **A table of authorisations instead of a per-day total** | More rows and queries for no benefit: Payments keeps the transaction history. |
| **2FA for freeze/unfreeze too** | Freezing a lost card must be instant (SCR-21 "Instant Lock"). |
| **The limit day in UTC** | A Lithuanian customer's "daily" limit would reset at 2-3 am local time. |

## Consequences

- Good:
  - The Payments module can now run against a real card check: frozen, cancelled and expired cards and the daily limit all work, tested with member 2's real `CardPaymentService`.
  - Users can manage their cards as SCR-21 shows.
- Bad / costs:
  - Until `CardPaymentService` calls `ReleaseAsync` after a failed debit, a declined debit still uses up that part of the day's limit (a test documents this).
  - The number is shown once; there's no "show card details again" flow.
- Follow-ups:
  - Member 2: call `ICardService.ReleaseAsync` in `CardPaymentService` when `DebitAsync` fails, and register the Payments module in the API now that `ICardService` exists.
  - Member 5 (round-up settings on SCR-21) can key them by card id.
