# ADR-M007: The application request carries what scoring needs; the rate is chosen later

- **Status:** Proposed
- **Date:** 2026-11-30
- **Area / owner:** Smart Mortgage API / member 3
- **Spec deviation:** Yes. The `POST /api/mortgages` body and response are changed.

## Context

The spec's `POST /api/mortgages` (§9.3) sends:

```json
{ "property_value": 250000, "down_payment": 50000, "amount": 200000, "term_months": 300, "rate_type": "fixed|variable" }
```

and answers `201 { "mortgage_id": "mtg_1", "status": "pending_review" }`.

That isn't enough for the spec's own flow:
- **DTI can't be computed.** The 35 % DTI check (§4.1, Fig. 1) needs income and existing debts, which the body lacks. SCR-06 *does* collect "Net Monthly Income" and "Existing Debt Load".
- **`rate_type` appears twice.** It's in this body and again in `POST /{id}/rate-decision`. Fig. 1 and SCR-08 choose the strategy **after** approval.
- **Missing inputs:** Story 1 requires proof of income and consent to credit checks, and SCR-06 has a "Purpose". The disbursement account (Fig. 1 `disburseLoan(accountId, amount)`; SCR-09 "Disbursement Account") isn't sent anywhere.
- **The response** stops at `pending_review`, but scoring happens immediately (ADR-M006).

`Evaluation.pdf`, criterion 8: "POST /mortgages has no income or debt fields, so the required DTI check cannot be computed. rate_type is sent both at creation and in /rate-decision."

## Decision

- **Request body** (camelCase, ADR-M002):

  | Field | Rule (violations give 400 `VALIDATION_FAILED` listing **every** bad field) |
  |---|---|
  | `propertyValue` | > 0, at most 2 decimals |
  | `downPayment` | ≥ 0, at most 2 decimals. 0 is allowed: it then fails LTV in scoring and is Rejected with a reason, not 400. |
  | `amount` | within `MinAmount`–`MaxAmount` (ADR-M020), 2 decimals, and **amount + downPayment = propertyValue** |
  | `termMonths` | within `MinTermMonths`–`MaxTermMonths` (ADR-M020) |
  | `purpose` | required: `Primary` or `BuyToLet` (SCR-06) |
  | `netMonthlyIncome` | > 0, 2 decimals |
  | `existingMonthlyDebt` | ≥ 0, 2 decimals |
  | `accountId` | required. It must be the applicant's **own** account (otherwise 403 `FORBIDDEN`), **Active** (otherwise 422 `ACCOUNT_NOT_ACTIVE`) and in **EUR** (otherwise 422 `ACCOUNT_CURRENCY_NOT_SUPPORTED`). Checked through `IAccountService.GetAccountsAsync`, with no access to the accounts schema. |
  | `incomeProofDocumentRef` | required, at most 500 characters (ADR-M015) |
  | `creditCheckConsent` | must be `true` (Story 1) |

- **No `rateType`/`rate_type` here.** The rate is chosen only via `POST /{id}/rate-decision` (Phase 7). Unknown fields are ignored, so a client sending the spec's `rate_type` gets a normal application, not an error.
- **Order of checks:**
  1. field validation (400),
  2. KYC (422 `KYC_NOT_VERIFIED`; nothing is stored, spec §11.1),
  3. the account (403/422),
  4. store in UnderReview, score, and Approved or Rejected (ADR-M006).
- **Response:** `201 Created` with `Location: /api/mortgages/{id}` and the full mortgage, including `state` (`Approved` or `Rejected`), `rejectionReasons`, and `scoring` (the SCR-07 report). A rejection is a **successful** request (201) with state `Rejected`, not an error. The application exists and its history can be read.

## Alternatives considered

| Option | Why not |
|---|---|
| **Keep the spec body and read income/debt from somewhere else** | No module owns a customer's income or debts. SCR-06 asks the customer for them, so they belong in this request. |
| **Keep `rate_type` here and ignore `/rate-decision`** | It contradicts Fig. 1/SCR-08 (choose after approval) and prevents re-choosing on SCR-08. |
| **Reject unknown fields** (strict JSON) | It would break clients written against the spec's example for no benefit. The rate field is simply not used. |
| **Return 422 for a rejected application** | The application *was* created and scored, and the customer needs its id to see the reasons (SCR-07B). 422 is for requests that create nothing. |
| **Require downPayment > 0** | The 15 % minimum is already enforced by LTV, which gives a clear rejection reason. A 400 would hide it. |

## Consequences

- Good:
  - Scoring has every input it needs.
  - All of SCR-06's fields are captured.
  - Approved and rejected cases are both reproducible from the API (the Phase 6 done-when).
- Bad / costs:
  - The body differs from §9.3, so clients must follow our OpenAPI document and `Mortgages.http`.
  - Account checks depend on `IAccountService.GetAccountsAsync` listing the user's own accounts (member 2).
- Follow-ups: Phase 7 adds `rate-decision` and `sign`.
