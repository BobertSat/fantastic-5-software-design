# ADR-P001: Card payments through the API; round-up announced, not charged

- **Status:** Proposed
- **Date:** 2026-12-04
- **Area / owner:** Payments / member 2 (cards: member 1; investments: member 5)
- **Spec deviation:** Yes. The spec has no card payment endpoint, and SCR-22 charges the round-up with the payment.

## Context

- Spec §2.1 Must #6: round-ups of card purchases are invested asynchronously. §6.8 (Fig. 13): `RoundUpDecorator` wraps a `BaseTransaction`. §6.9 / §9.4: `PaymentCompleted { transaction_id, user_id, amount, rounded_amount, currency }`; "if rounded_amount > 0, create a micro-investment". §11.1: "Card frozen? Payments rejected; account stays active."
- SCR-22 shows "Base Amount EUR 2.40, Round-Up +EUR 0.60, TOTAL CHARGED EUR 3.00".
- Our evaluation (`Evaluation.pdf`, criterion 8): "Many use cases have no endpoint: card payments (needed for the whole round-up flow)".
- Our commitment (`EuroGlobe Bank Implementation.pdf`): "Card payments are rounded up to the next whole euro and the difference is invested asynchronously after the payment completes."
- Team decision on #13 (ADR-I001): **Investments decides and charges the round-up**, because the user's settings (on/off, multiplier) live there.
- Member 1's `ICardService` (ADR-S006) checks the card and reserves the amount against the daily limit; `ReleaseAsync` gives it back.

## Decision

- **Endpoint** `POST /api/cards/{cardId}/payments { amount, currency, merchant }` → 200 receipt `{ transactionId, merchant, amount, roundUpAmount, totalCharged, currency }`. It stands in for a shop's card terminal; the **signed-in user must own the card**.
- **Flow** (`CardPaymentService`):
  1. `BaseTransaction` (amount > 0, 2 decimals) → else 400 `VALIDATION_FAILED`.
  2. Round-up computed by `RoundUpDecorator`, **only for EUR** payments (ADR-A003); other currencies announce 0.
  3. `ICardService.ValidateForPaymentAsync(card, purchase amount)`; a refusal returns its code.
  4. Card of another user → `ReleaseAsync`, 403 `CARD_NOT_YOURS`.
  5. One `CardPayment` ledger line for the **purchase only**, reference = the payment's transaction id. If the debit fails → `ReleaseAsync`, and the account code (e.g. `INSUFFICIENT_FUNDS`).
  6. Publish `PaymentCompleted(transactionId, userId, amount, roundUp, currency, accountId)` (the card's account, so the round-up is charged there, ADR-I006); a publish failure never fails the payment (§3.3 fault isolation).
- **Status codes:** `INVALID_AMOUNT` 400, `CARD_NOT_YOURS` 403, `CARD_NOT_FOUND` 404, `CARD_FROZEN` / `CARD_CANCELLED` / `CARD_EXPIRED` 409, `DAILY_LIMIT_EXCEEDED` / `CARD_PAYMENT_DECLINED` / `PAYMENT_FAILED` 422; account codes as in ADR-A001.
- **For Investments:** `PaymentCompleted.TransactionId` equals the ledger reference of the purchase and is the de-duplication key. Investments charges the round-up with `DebitAsync(..., [LedgerLine(amount, RoundUp, …)], transactionId)` after applying the user's settings (ADR-I001).

## Alternatives considered

| Option | Why not |
|---|---|
| Charge purchase + round-up together (SCR-22's "TOTAL CHARGED 3.00") | Payments can't see the user's round-up settings, so it would charge money that is then not invested, or invest money never charged (member 3's analysis on #13). |
| No ownership check (the card id as the only credential) | Anyone who learns a card id could pay with it. |
| Round up every currency | The commitment says "next whole euro"; no FX rules exist (ADR-A003). |

## Consequences

- Good: the whole round-up flow can be demoed through the API; card limits stay correct when a payment fails; investing can never make a payment fail.
- Bad / costs: the receipt's total is the purchase only; the round-up shows up later as its own ledger line, charged by Investments. Until member 5's handler exists, round-ups are announced but not charged.
