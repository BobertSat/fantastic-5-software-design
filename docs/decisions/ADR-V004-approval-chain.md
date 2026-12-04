# ADR-V004: Approval chain for vault withdrawals

- **Status:** Proposed
- **Date:** 2026-12-02
- **Area / owner:** Shared Vaults / member 4
- **Spec deviation:** Gap filled (the spec names the links but not what each one checks or how a failure is reported)

## Context

- Spec (`first-lab-assignment.pdf`):
  - §6.7 / Fig. 12: "The BalanceValidator checks that sufficient funds are available, the SignatureValidator verifies that the required member approvals have been collected, and the ExecutePaymentHandler processes the withdrawal. If a validation fails, the chain stops and the withdrawal is rejected."
  - SCR-20 shows the three links' results and "APPROVED & SETTLED".
  - §11.2: only Active members may approve.
- The money is reserved when the request is created (SCR-18, ADR-V005), and the payment goes through the vault's account gateway (ADR-V002).

## Decision

**Chain of Responsibility**, in the order of Fig. 12:
- `WithdrawalHandler` is the base: `SetNext(next)` returns `next`, so links can be chained, and `PassOnAsync` hands over to the next link (the same shape as the accounts module's `TransferHandler`).
- `WithdrawalChain` builds `BalanceValidator → SignatureValidator → ExecutePaymentHandler` and runs it for one vault and one request.

| Link | Passes when | Stops with |
|---|---|---|
| `BalanceValidator` | the vault is Active, and its account's balance and reserved total (balance − available) both cover the amount | "The vault is not active.", "Insufficient reserved funds: …", or "The vault's account could not be read: …" |
| `SignatureValidator` | Approve votes from **distinct Active members** ≥ the vault's threshold | "n of t required approvals from active members." |
| `ExecutePaymentHandler` | `TransferReservedAsync(account, toIban, amount, reference = request id)` succeeds | "The payment was refused: …" |

- **A stop is a result, not an exception:** `ChainResult(Succeeded, StoppedBy, Reason)`. The caller (ADR-V005) marks the request `Executed`, or `Fail(reason)`, which means `Rejected` with `failureReason`, and releases the money.
- Only account refusals (`VaultAccountException`) become stops. Any other exception propagates, so a bug isn't recorded as a business rejection.
- The chain never changes the request or the vault. Only the last link moves money.
- **Reserved total, not per request:** reservations in Contracts (`ReserveAsync` / `ReleaseAsync`) are per account and carry no reference, so the balance check can only see the account's total reserved amount.

No "Differences from the spec" table: this ADR defines no API and no tables.

## Alternatives considered

| Option | Why not |
|---|---|
| **Throw an exception to stop** | The caller would have to tell business stops apart from bugs by exception type; a result keeps that explicit. |
| **Check the available balance (as the spec's wording suggests)** | The money for this request is already reserved, so available no longer includes it; it would refuse every valid payout. |
| **Count every approval, not only Active members'** | §11.2 says Active members only. |
| **Let each link change the request** | Changes would be spread over three classes; one place (the service) applies the outcome. |

## Consequences

- Good:
  - Each link is tested alone and the whole chain is tested in order (pass, each failure).
  - New checks, such as a daily limit, are one more link.
- Bad / costs:
  - With amount-based reservations, the balance check can't prove that this particular request's money is still reserved, only that enough is.
