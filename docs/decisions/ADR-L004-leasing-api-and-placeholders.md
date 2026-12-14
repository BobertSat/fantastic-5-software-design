# ADR-L004: Leasing API, current user and KYC, and down payment and first payment at approval

- **Status:** Proposed
- **Date:** 2026-11-29. **Updated 2026-12-06:** the leasing module uses the shared `ICurrentUser` from Contracts (the Identity module's login token) instead of its own `X-User-Id` placeholder, and the shared `IKycStatusService` instead of a configured list. Account refusals at approval are now told apart by `AccountOperationException.Code`, and a group (vault) account can't be chosen to pay. **Updated 2026-12-10:** the approve and contract responses name the check that refused a contract (`failedCheck`).
- **Area / owner:** Leasing / member 4
- **Spec deviation:** Yes. TOTP is required at approval, although spec §11.2 removed 2FA.

## Context

The spec (`first-lab-assignment.pdf`) §9 defines `POST /api/leasing` (returns `status: "draft"`) and `POST /api/leasing/{id}/approve` (returns `status: "active"`). Several things the API needs don't exist yet or are unclear:
- at first main had no signed-in user and no KYC service (module 1 owns both); Contracts now has `ICurrentUser` and `IKycStatusService`;
- the spec doesn't say when the first payment is taken: Fig. 2 checks the balance at approval, while the API example only shows a `first_billing` date;
- the spec has a down payment (§2.1 Must 4, §9.3, SCR-12) that lowers the monthly fee, but never says when or by whom it is collected;
- §11.2 removed 2FA, but our implementation plan (`EuroGlobe Bank Implementation.pdf`) requires a TOTP to sign financial commitments;
- there is no error format for leasing yet.

## Decision

**Who is calling:** `EuroGlobe.Contracts.Interfaces.ICurrentUser`, implemented by the Identity module from the login token (ADR-S001). No signed-in user gives **401** `UNAUTHENTICATED`. (Until 2026-12-06 the module had its own placeholder that read an `X-User-Id` header in every environment, so anyone could act as anyone; it is gone, and the header is ignored.)
**KYC:** `EuroGlobe.Contracts.Interfaces.IKycStatusService`, implemented by the Identity module. A user who isn't verified (unknown users aren't) gets **422** `KYC_INCOMPLETE` when asking for a quote (spec §11.1). (Until 2026-12-06 a configured list, `Leasing:Kyc:UnverifiedUserIds`, stood in; everyone else counted as verified. The setting is gone.)

**Routes** (`api/leasing`, camelCase JSON, enums as names):

| Request | Result |
|---|---|
| `GET vehicles` | the catalog |
| `POST` `{ vehicleId, accountId, termMonths, annualKm, downPayment, insurance, extendedWarranty, travelCoverage }` | **201** with `Location` and the Draft contract |
| `POST {id}/approve` `{ totpCode }` | **200** `{ id, status, monthlyFee, nextBillingDate, rejectionReason, failedCheck }`, both when approved (`Active`) and when a check refused it (`Rejected`) |
| `GET` | my contracts, newest first |
| `GET {id}` | one of my contracts |

**`failedCheck`** is `Balance`, `Insurance` or `Dealer` for a Rejected contract, and null otherwise. SCR-13 shows the facade's three checks; the facade stops at the first that fails, so the ones after it were never run. It is worked out from the stored `rejectionReason` (the module's own reason constants), so it needs no column and older rejected contracts have it too; a reason the module doesn't know (another insurer implementation) gives null. The contract view (`POST`, `GET`, `GET {id}`) has it as well, so SCR-13 shows the same after a reload.

**Errors** are ProblemDetails with a `code` extension, the same shape as the demo endpoints (`ProblemWithCode`):

| Status | Code | When |
|---|---|---|
| 400 | `LEASING_VALIDATION` | the builder's errors (keyed by field), or a malformed body |
| 401 | `UNAUTHENTICATED` | not signed in (no valid login token) |
| 403 | `INVALID_TOTP` | wrong code at approval |
| 404 | `LEASING_NOT_FOUND`, `VEHICLE_NOT_FOUND` | missing, or someone else's contract (they look the same, so ids can't be probed) |
| 409 | `INVALID_LEASING_STATE` | approving a contract that isn't a draft |
| 422 | `KYC_INCOMPLETE`, `ACCOUNT_NOT_OWNED`, `ACCOUNT_NOT_ELIGIBLE`, `ACCOUNT_CURRENCY` | a quote the rules refuse (`ACCOUNT_NOT_ELIGIBLE`: a group / vault account) |
| 422 | `INSUFFICIENT_FUNDS`, `ACCOUNT_NOT_ACTIVE`, `PAYMENT_FAILED` | the account refused the down payment and first payment at approval (see step 6) |

**Quote:** user, then KYC, then vehicle, then the builder (ADR-L002), then the account check, then save and audit. The account must be one of the user's own (`GetAccountsAsync`), not a group account (the accounts module refuses to debit those: `GROUP_ACCOUNT_DEBIT`), and in EUR.

**Approval, in one database transaction:**
1. Load the contract with `SELECT … FOR UPDATE`, so a second approval of the same contract waits and then gets 409 instead of a second debit. Return 404 if it's missing or not the user's.
2. Check the TOTP (`IScaService`). Return 403 if it's wrong; no money is taken.
3. The contract must be `Draft` (409).
4. Run the facade (ADR-L003). If a check fails: `Reject(reason)`, audit, save, return `Rejected`.
5. If all pass: debit the **down payment and the first payment now**, in one all-or-nothing call: `DebitAsync(accountId, [LedgerLine(downPayment, Withdrawal, "Leasing {id} down payment"), LedgerLine(fee, Withdrawal, "Leasing {id} payment 1")], reference: contractId)`. The down-payment line is left out when it is 0, because the accounts module refuses a 0 line. Then `Activate(today)` and `RecordPayment(today)`, audit, save. The next billing date is one month later.

   The bank collects the down payment, as part of financing the car; it is not paid to the dealer directly. The facade's balance check (ADR-L003) therefore asks for `DownPayment + MonthlyFee`.
6. If the account refuses, at the facade's balance read or at the debit, it throws an `AccountOperationException` (Contracts). Nothing is saved, so the contract stays `Draft` and the customer can approve again. The account's code decides the answer, and is logged:
   - `INSUFFICIENT_FUNDS` → 422 `INSUFFICIENT_FUNDS` (the balance changed after the check);
   - `ACCOUNT_NOT_ACTIVE` → 422 `ACCOUNT_NOT_ACTIVE`;
   - any other code → 422 `PAYMENT_FAILED`, naming the code in the message.

   Any other exception is a bug and is not caught: 500, and the contract still stays `Draft`. (Until 2026-12-06 every exception was turned into `PAYMENT_FAILED`, because Contracts had no account error type.)

The audit log records `LEASING_QUOTE_CREATED`, `LEASING_APPROVED` and `LEASING_REJECTED`.

**Migrations:** the module has its own `__EFMigrationsHistory` in schema `leasing` and four seeded demo cars with fixed ids. Apply them once per database:

```
dotnet ef database update --project src/EuroGlobe.Leasing --startup-project src/EuroGlobe.Api --context LeasingDbContext
```

## Differences from the spec

**API** (spec §9 example, SCR-11 to SCR-14):

| Spec | Ours | Why |
|---|---|---|
| snake_case JSON (`vehicle_id`, `term_months`, `annual_km`, `down_payment`) | camelCase (`vehicleId`, `termMonths`, `annualKm`, `downPayment`) | the API's default, same as the other modules' endpoints |
| String ids (`"veh_1"`, `"lsg_1"`, `#LSG-4019`) | Guids | team convention |
| `"insurance": "full"` | `"FullKasko"` / `"Franchise"` | the two SCR-12 options, as enum names |
| not in the request | adds `accountId`, `extendedWarranty`, `travelCoverage` | the SCR-14 direct-debit account; the Decorator add-ons |
| Response `leasing_id`, `status: "draft"`, `monthly: 429.00` | `id`, `status: "Draft"`, `monthlyFee: 428.42` (the full contract view) | enum names (ADR-L001); the fee comes from our formula, which gives 428.42 for the spec example (ADR-L002) |
| Approve: no body | `{ totpCode }` | the SCA deviation in this ADR |
| Approve response `status`, `first_billing` | `id`, `status`, `monthlyFee`, `nextBillingDate`, `rejectionReason`, `failedCheck` | payment 1 is taken at approval, so the next billing is one month later; a rejection is a 200 with a reason and the check that failed (SCR-13) |
| Only the two `POST` routes | adds `GET vehicles`, `GET`, `GET {id}` | the SCR-11 catalog and SCR-14 views need them |
| SCR-12 down payment pre-filled at 10% | no default; 0 is allowed (ADR-L002 range) | the client decides |

**Tables** (spec Fig. 15, `LeasingContract`; ours are `leasing.leasing_contracts` and `leasing.vehicles`):

| Spec | Ours | Why |
|---|---|---|
| `contract_id` | `id` | naming |
| `car_model` VARCHAR(100) | `vehicle_id`, a foreign key to `leasing.vehicles` (model, VIN, price, dealer, stock) | the catalog, the dealer check and the insurer limit need more than a name |
| `duration_months`, `annual_mileage_limit` | `term_months`, `annual_km` | shorter names, same meaning |
| `insurance_option` (one text column) | `base_insurance`, `has_extended_warranty`, `has_travel_coverage`, `insurance_monthly_price` | the Decorator add-ons are stored separately, and the insurance price is kept for the fee breakdown |
| no state column (`euroglobe.sql` has `status`) | `state` | the states in ADR-L001 |
| links to the account only | adds `user_id` (`euroglobe.sql` also has it) | ownership checks and "my contracts" |
| not in Fig. 15 | `down_payment`, `vehicle_price`, `residual_value` | pricing (ADR-L002); the down payment is also charged at approval |
| not in Fig. 15 | `billing_anchor`, `next_billing_date`, `last_payment_on`, `payments_made`, `rejection_reason`, `created_at` | billing (ADR-L005), rejection reasons (ADR-L003), and listing newest first |

`account_id` and `monthly_fee` (DECIMAL(19,2)) are the same as in Fig. 15.

## Alternatives considered

| Option | Why not |
|---|---|
| **Keep a leasing-only current user** | Two ways to know the caller would drift apart; the shared contract is the Identity module's. |
| **First payment on the first billing date** | Fig. 2 checks the balance at approval. Charging then means the approval is backed by money, not just a balance read. |
| **Down payment paid to the dealer, outside the bank** | Nothing in the spec models a dealer payment, and the fee is already lowered by the down payment, so the bank must be sure it was paid. |
| **Down payment and payment 1 as two separate debits** | The first could succeed and the second fail, leaving money taken and the contract still a draft. One call with two lines is all or nothing. |
| **No TOTP, as spec §11.2** | Signing a multi-year commitment without strong authentication contradicts our implementation plan and PSD2-style SCA. |
| **Return 422 for a rejected approval** | A refusal by the insurer or dealer is a valid business outcome with a stored reason, not a client error. |
| **Optimistic concurrency (row version) instead of a row lock** | Would detect the second approval only at save time, after its debit had already happened. |
| **Let the accounts exception through** | Gives a 500 for a common case (no money, frozen account). |
| **Catch every exception as `PAYMENT_FAILED`** (as before 2026-12-06) | Hides bugs as business refusals, and the customer can't tell "no money" from "account blocked". |

## Consequences

- Good:
  - The spec's draft → active flow works end to end, and every refusal has a readable reason and a code.
  - A double click on "approve" can't charge twice.
- Bad / costs:
  - The down payment and first payment are taken while the row lock is held, so a slow accounts call holds the lock for that time.
  - The customer needs the down payment plus one fee in the account at approval (6,048.42 EUR for the spec example), not just the fee.
  - If the app crashes after the debit but before the save, the money is taken and the contract is still a draft. The ledger entry's reference (the contract id) makes this visible (see ADR-L005).
- Follow-ups:
  - None for identity and KYC: both come from the Identity module now.
