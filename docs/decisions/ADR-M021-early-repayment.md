# ADR-M021: Early repayment: two modes, Active only, nothing due, recorded per repayment

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Smart Mortgage early repayment (SCR-10) / member 3
- **Spec deviation:** Yes. `mode` is added to `/amortize`, and a new table replaces SCR-10's `Amortization(applied_to)`. The rest fills gaps.

## Context

Our commitment (`EuroGlobe Bank Implementation.pdf`): "early repayment (reduce term **or** reduce payment)". The spec doesn't support this:
- §9.2 `POST /api/mortgages/{id}/amortize` takes only an amount, so it can't say which of the two options SCR-10 offers.
- SCR-10 binds its result to `Amortization(applied_to)`, an entity that appears in no class or ER diagram (Fig. 15) and in no SQL table.
- The spec doesn't say:
  - which states allow it (Fig. 8 has no early-repayment transition);
  - what happens to installments already due;
  - how the new term or installment is computed;
  - what happens when the whole balance is repaid.
- `Evaluation.pdf`: criterion 3 ("SCR-10 refers to an Amortization entity that does not exist") and criterion 8 (the `/amortize` body).

## Decision

**Endpoints** (ADR-M019)
- `GET /api/mortgages/{id}/amortize/preview?amount=` shows both options. It changes nothing and needs no TOTP.
- `POST /api/mortgages/{id}/amortize {amount, mode: ReduceTerm | ReducePayment, totpCode}` applies one. It needs TOTP (ADR-M013).

**The two modes**, on the scheduled future installments, in `decimal` (ADR-M004):
- **ReduceTerm:** the shortest whole term whose annuity installment is **at most the current one**. Example: €10,000 off €200,000 at 3.65 % gives 277 months instead of 300.
  - The installment is then recomputed for that term, so it can drop by a few euros (€1,017.41 to €1,015.97). The term is what really shrinks.
  - Every installment stays a regular annuity, so a later Euribor change (ADR-M011) re-amortizes it like any other.
- **ReducePayment:** the same number of installments, a lower one (€966.54 in the same example).
- The new installments keep the existing due dates, starting at the next one.
- **Interest saved** = interest of the old future schedule − interest of the new one. It is shown for both modes in the preview and returned by the POST.

**Rules**, checked in this order before the code is asked for:
1. Request: `amount` > 0 with whole cents, `mode` given, `totpCode` given; otherwise **400** listing every bad field. The preview checks only `amount`.
2. Not the owner: **403**. Unknown mortgage: **404**.
3. **Active only:** Delinquent, or not yet signed, gives **409**. A customer in arrears pays what is overdue first (ADR-M009).
4. Nothing may be due on or before today (an installment due today that the daily job hasn't collected yet): **422 `INSTALLMENTS_DUE`**. Arrears are never skipped by repaying future principal.
5. More than the remaining principal: **422 `AMOUNT_EXCEEDS_REMAINING`**.
6. ReducePayment that would leave an installment of €0.00 (a remainder of a few cents over many months): **422 `REMAINDER_TOO_SMALL`**. The preview shows `reducePayment: null` in that case.
7. Then the TOTP code (**422 `SCA_FAILED`**), then the available balance (**422 `INSUFFICIENT_FUNDS`**).

**Applying it**
- The account is debited once, and the change is saved with the ADR-M016 sequence (save, debit, commit, credit back if the commit fails). A refused debit returns 422 with the account module's code and changes nothing.
- The future installments are **rewritten in place**, and the ones no longer needed are deleted. No new rows, so the `(mortgage_id, seq)` unique index is never violated. Paid installments are untouched.
- The remaining principal, installment, remaining term and next due date are updated.
- No fee: the whole amount reduces principal (ADR-M020).
- **Repaying everything** (amount = remaining principal), in either mode:
  - no installments are left;
  - **Closed (Repaid)**, which unsubscribes it from Euribor (ADR-M012);
  - the last agreed installment stays on record.
- A partial repayment leaves a variable mortgage **subscribed**, so the next Euribor change still applies.

**Record:** each repayment is stored in `mortgages.mortgage_early_repayments`: amount, mode, old/new installment, old/new term, interest saved, at. This is what SCR-10's `Amortization(applied_to)` was meant to be. It is also audited as `MORTGAGE_EARLY_REPAYMENT`.

## Alternatives considered

| Option | Why not |
|---|---|
| **ReduceTerm keeps exactly the old installment, with a smaller last one** | It's closer to some banks, but the schedule would no longer be a plain annuity. Euribor recalculation (ADR-M011) would then have to treat the irregular last installment specially. The difference is a few euros a month. |
| **Allow it while Delinquent** (money is money) | The customer could repay future principal while installments stay overdue. Fig. 8 shows the way out of Delinquent as "overdue amount paid". |
| **Apply the amount to due installments first** | It mixes two operations with different rules (TOTP vs none, ADR-M013). `POST /{id}/payments` already pays arrears. |
| **Regenerate the schedule (delete and insert all future rows)** | Same result, but deleting and inserting the same `seq` in one save can hit the unique index, depending on EF Core's command order. Updating in place avoids that. |
| **Only an audit entry, no table** | SCR-10 shows past repayments, and the audit log belongs to member 1 and isn't queryable by this module. |
| **No preview endpoint** (compute in the frontend) | It would duplicate the decimal annuity math in TypeScript, where the rounding easily drifts by a cent. |

## Consequences

- Good:
  - Both promised options work and are shown before the customer commits.
  - The numbers are verified against an independent Python `decimal` oracle (tests).
  - Arrears and early repayment never mix.
  - A full repayment ends the lifecycle cleanly.
- Bad / costs:
  - One more table and migration (`AddEarlyRepayments`).
  - In ReduceTerm the installment can drop slightly, which the preview shows.
  - Early repayment is blocked on a due date until the daily job has run (02:00 UTC), a window of a few hours at most.
