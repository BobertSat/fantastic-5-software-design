# ADR-A001: Account errors carry a code and become problem details

- **Status:** Proposed
- **Date:** 2026-12-04
- **Area / owner:** Accounts / member 2 (shared contract, used by every module)
- **Spec deviation:** Yes. §9.1 says "No custom error codes are needed" and defines no error body.

## Context

- Spec (`first-lab-assignment.pdf`) §9.1 lists only status codes (400, 403, 404, 409, 422).
- Our evaluation (`Evaluation.pdf`, criterion 8): "No error response body is defined."
- ADR-M018 (member 3) already uses RFC 7807 problem details with a `code` field for mortgages, and asks member 2 for the team-wide part.
- Other modules call `IAccountService` but could only `catch (Exception)`: the Accounts exceptions lived in the Accounts project, which other modules must not reference (Leasing and Vaults both noted this).

## Decision

- **Contracts:** `AccountOperationException` with a stable `Code`. Every error `IAccountService` throws on purpose derives from it.

  | Code | HTTP | Examples |
  |---|---|---|
  | `VALIDATION_FAILED` | 400 | amount ≤ 0 or more than 2 decimals, currency not 3 letters, invalid IBAN |
  | `GROUP_ACCOUNT_DEBIT` | 403 | debit or transfer from a vault's group account |
  | `TRANSFER_FORBIDDEN` | 403 | wrong TOTP |
  | `ACCOUNT_NOT_FOUND` | 404 | unknown account |
  | `ACCOUNT_NOT_ACTIVE` | 409 | blocked or closed account |
  | `CONCURRENT_UPDATE` | 409 | the account was changed by another request at the same time (try again) |
  | `INSUFFICIENT_FUNDS` | 422 | not enough available (or reserved) money |
  | `KYC_NOT_VERIFIED` | 422 | opening an account or transferring before KYC is verified (spec §11.1) |
  | `CURRENCY_MISMATCH`, `TRANSFER_REJECTED` | 422 | wrong currency, SEPA rejected, SEPA in a non-EUR currency |

- **API:** `AccountProblemDetailsFilter`, registered for every controller, turns an `AccountOperationException` into problem+json in the ADR-M018 shape (`type`, `title`, `status`, `detail`, `traceId`, `code`). Other exceptions are left alone, so the modules' own filters (mortgages, leasing, vaults) keep working.
- Programming mistakes (an empty IBAN, an unknown enum value) stay `ArgumentException` and remain 500.

## Alternatives considered

| Option | Why not |
|---|---|
| Map every `ArgumentException` to 400 | Would hide real bugs in any module as "invalid request". |
| One global middleware for all modules' exceptions | Each module already maps its own; a middleware would need to know every module's exception types. |
| Keep exceptions in Accounts only | Other modules can't tell "insufficient funds" from "account not found". |

## Consequences

- Good: callers in any module can switch on `Code`; API clients get a readable body instead of 500.
- Bad / costs: one more type in Contracts; new failure kinds need a code and a row here.
- Follow-ups: Leasing and Vaults can catch `AccountOperationException` instead of `Exception`.
