# ADR-M009: Daily automatic repayment; Delinquent on the due date; back to Active when paid

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Smart Mortgage repayments / member 3 (job infrastructure ADR-J001)
- **Spec deviation:** Gap filled (the spec has no repayment process or delinquency trigger)

## Context

Fig. 8: "If payments are missed, it may enter Delinquent; it can later return to Active after regularisation" (§6.3), with the labels "payment overdue" and "overdue amount paid". The spec never says how installments are paid, what "missed" means, when exactly the state changes, or how a customer regularizes. `Evaluation.pdf`:
- criterion 2: "Must #3 implies monthly repayments, but no process, scheduler or flow describes [them]";
- criterion 3: "The document also does not say what moves a mortgage into Delinquent".

Our commitment (`EuroGlobe Bank Implementation.pdf`): "A daily background job will detect missed payments and move the mortgage to Delinquent, and back to Active once paid."

## Decision

**Automatic collection: the daily job `mortgage-repayments`**
- It runs at `Mortgages:RepaymentJobTimeUtc` (02:00 UTC) on the shared scheduler (ADR-J001) and uses only the job's clock (ADR-J002), so the demo can move time.
- For every Active or Delinquent mortgage, each in its own DI scope (one failure is logged and counted, and never stops the others):
  1. It takes the unpaid installments **due on or before today, oldest first**.
  2. It collects the **longest oldest-first run the available balance covers** (`GetAvailableBalanceAsync`), in **one all-or-nothing multi-line debit** (`IAccountService.DebitAsync(lines)`, one ledger line per installment). This follows the ADR-M016 sequence: save, debit, commit, compensate on a failed commit.
  3. The rest of what is due becomes **Overdue**. A newer installment is never paid before an older one.
  4. If the account refuses the debit after all, everything due is treated as missed.
- **Idempotent:** paid installments are never collected again. A second run on the same day finds nothing new and writes nothing. It retries Overdue ones and collects them once the money is there.

**Lifecycle after each attempt** (`RepaymentLifecycle`, used by the job and the manual payment):
- **Delinquent with nothing overdue → Active** ("All overdue installments paid").
- **Active with an Overdue installment for ≥ `DelinquencyGraceDays` (default 0) → Delinquent**, `delinquent_since` = that installment's due date + grace. With grace 0, a mortgage is **Delinquent on the due date** itself.
- Delinquent for too long → Closed (Terminated): see ADR-M010.
- Active with nothing left to repay → **Closed (Repaid)**, which unsubscribes it from Euribor (ADR-M012).

**Manual payment: `POST /api/mortgages/{id}/payments`** (the customer's way back from Delinquent)
- It pays **every installment due so far** (overdue first, oldest first) in one debit. It needs **no TOTP** (ADR-M013).
- Not enough available money: **422 `INSUFFICIENT_FUNDS`**, nothing paid. There are no partial payments.
- Nothing due: **422 `NOTHING_DUE`**. Not Active or Delinquent: **409**.
- The response gives the installments and amount paid, the new state, the remaining principal and the next due date.

**Audit and visibility**
- Every paid installment stores `paid_at` and `paid_amount`, and the balance, remaining term and next due date move on.
- `MORTGAGE_INSTALLMENTS_PAID` and every state change are audited.
- The response shows `delinquentSince`.

## Alternatives considered

| Option | Why not |
|---|---|
| **Pay whatever is affordable, in any order** | Paying a newer installment while an older one stays overdue keeps the mortgage Delinquent and confuses the history. Oldest first is the norm for arrears. |
| **Partial payment of an installment** | The spec has no partial state. Partial amounts complicate interest and the schedule for no demo benefit. |
| **A grace period of several days by default** | We agreed on "Delinquent on the due date". The grace is configurable, so a bank-like 5–15 days is a settings change, tested at 3 days. |
| **The customer pays each installment manually** | Our commitment is a daily automatic job. The manual endpoint exists only to settle arrears. |
| **Separate debits per installment** | They aren't all-or-nothing, so a failure halfway would leave some paid and some not. The multi-line debit gives one ledger entry per installment, atomically. |

## Consequences

- Good:
  - Fig. 8's Active ⇄ Delinquent loop is fully automatic and demo-able ("advance the clock, run the job, Delinquent, pay, Active", tested through the admin endpoints only).
  - Money and state stay consistent (ADR-M016).
  - Running the job twice is harmless.
- Bad / costs:
  - A customer with almost enough money pays nothing for the installment they can't cover.
  - The job processes mortgages one by one: fine for the demo, would be batched at scale.
  - The repayment time is in UTC, not the customer's local time.
