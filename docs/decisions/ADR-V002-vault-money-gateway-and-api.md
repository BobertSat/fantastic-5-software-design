# ADR-V002: Vault money in a group account, the account gateway, and the vault API

- **Status:** Proposed
- **Date:** 2026-12-02. **Updated 2026-12-06:** the accounts module now opens group accounts and pays out reserved funds (#21), so the vault pays through `AccountServiceVaultGateway`; the in-memory gateway and the demo deposit endpoint are gone.
- **Area / owner:** Shared Vaults / member 4 (accounts are member 2's)
- **Spec deviation:** Yes. See "Differences from the spec".

## Context

- Spec (`first-lab-assignment.pdf`):
  - A vault is a "shared account with multi-signature rules" (§11.3).
  - SCR-15 binds "Next" to `Account(type='group')` (Table 8.5).
  - SCR-17 shows "Vault Account: #LT99..402 (GroupAccount)".
  - SCR-18 says "funds reserved immediately".
  - Fig. 15 has no vault table: `WithdrawalRequest.vault_id` points at `Account`.
- `euroglobe.sql`, by contrast, keeps `vaults.balance` itself.

So the vault's money belongs in a group account owned by the accounts module (member 2). The vault module keeps only the vault's rules: members, threshold and status.

The ordinary `TransferAsync` can't pay a vault withdrawal out: its `BalanceHandler` checks the **available** balance, so the money a withdrawal reserved blocks its own payout, and its `ScaHandler` checks the TOTP of the **account owner**, while a vault payout is authorised by the approvers' TOTPs (ADR-V005). At first `IAccountService` also couldn't open a group account from another module. Member 2 added both in #21:
1. `OpenGroupAccountAsync(ownerId, currency)` → `AccountSummary`;
2. `TransferReservedAsync(fromAccountId, toIban, amount, reference)`: pays out reserved money (lowering balance and reserved together) without the owner's TOTP, and pays a reference only once.

## Decision

**Money:**
- The vault module defines `IVaultAccountGateway` with exactly what it needs:
  - `OpenGroupAccountAsync(ownerId, currency)` → `(accountId, iban)`;
  - `GetBalanceAsync` and `GetAvailableBalanceAsync`;
  - `ReserveAsync` and `ReleaseAsync`;
  - `TransferReservedAsync(accountId, toIban, amount, reference)`.
- **`AccountServiceVaultGateway`** implements it over `IAccountService` and is the registered gateway:
  - finalize opens the group account with `OpenGroupAccountAsync(vault creator, "EUR")` and stores its id and IBAN;
  - balances, reservations and releases go straight to the account;
  - payouts use `TransferReservedAsync` with `reference` = the withdrawal request id, so every payment can be traced to its request, and a retry after a crash can't pay twice.
- Failures: every `AccountOperationException` becomes a `VaultAccountException` with the same code (`INSUFFICIENT_FUNDS`, `ACCOUNT_NOT_FOUND`, `ACCOUNT_NOT_ACTIVE`, `TRANSFER_REJECTED`, …), except `VALIDATION_FAILED`, which becomes `INVALID_AMOUNT`. The vault service turns them into 422 `VAULT_ACCOUNT_UNAVAILABLE`, or 422 `INSUFFICIENT_FUNDS` for withdrawals; the approval chain treats them as a stop (ADR-V004). Any other exception is not caught (500).
- **Deposits:** members deposit with an ordinary transfer to the vault IBAN (`POST /api/accounts/{id}/transfers`); a group account receives transfers like any EUR account. No vault code is involved.
- **Owner:** the group account's owner is the vault creator. Money leaves it only through `TransferReservedAsync`: the accounts module refuses `DebitAsync` (`GROUP_ACCOUNT_DEBIT`) and the owner's own transfers (`TRANSFER_FORBIDDEN`).
- Tests use an in-memory fake of the gateway; end-to-end tests run the real accounts module on the test database.

**Current user:** the shared `EuroGlobe.Contracts.Interfaces.ICurrentUser`, implemented by the Identity module from the login token (ADR-S001); no signed-in user is a 401. (Updated 2026-12-06: it replaces the module's own copy of the mortgages placeholder, which also accepted an `X-User-Id` header in Development.) No KYC gate, because §11.1's KYC list doesn't include vaults.

**API** (`api/vaults`, camelCase, enum names, problem details with `code` per ADR-M018):

| Request | Result |
|---|---|
| `POST` `{ name, currency, members: [userIds], threshold? }` | 201 + `Location`, the vault |
| `POST {id}/invitations` `{ userId }` | 200, the vault |
| `POST {id}/invitations/accept` | 200 |
| `POST {id}/invitations/decline` | 200 |
| `POST {id}/finalize` | 200. Opens the group account, stores `accountId` + `iban`; the vault becomes `Active` |
| `GET` | my vaults (Active member or invited), newest first |
| `GET {id}` | members, threshold, status, IBAN, and `balance` / `availableBalance` from the gateway when Active (`null` otherwise) |

| Status | Code | When |
|---|---|---|
| 400 | `VALIDATION_FAILED` | invalid fields or a malformed body |
| 401 | `UNAUTHENTICATED` | no user |
| 403 | `NOT_VAULT_ADMIN` | a member (or invitee) who isn't the admin invites or finalizes |
| 404 | `VAULT_NOT_FOUND` | the vault doesn't exist **or** you aren't in it (not a member, or declined), so vaults can't be probed |
| 409 | `INVALID_VAULT_STATE`, `ALREADY_MEMBER`, `INVITATION_NOT_OPEN` | ADR-V001 |
| 422 | `MAX_MEMBERS_REACHED`, `NOT_ENOUGH_MEMBERS`, `THRESHOLD_TOO_HIGH`, `VAULT_ACCOUNT_UNAVAILABLE` | ADR-V001; the account couldn't be opened or used |

Every change locks the vault row (`SELECT … FOR UPDATE`) in a transaction, so a double finalize opens one account. Every change is audited: `VAULT_CREATED`, `VAULT_MEMBER_INVITED`, `VAULT_INVITATION_ACCEPTED`, `VAULT_INVITATION_DECLINED`, `VAULT_FINALIZED`, `VAULT_DEMO_DEPOSIT`.

**Tables** (schema `vaults`, ADR-M001):
- `vaults(id, name, currency char(3), created_by, threshold, status, account_id, iban unique, created_at)`;
- `vault_members(vault_id, user_id)` as the primary key, so a user is in a vault once, plus `role`, `status`, `invited_at`, `responded_at`, and an index on `user_id`.

## Differences from the spec

| Spec | Ours | Why |
|---|---|---|
| §9.3 `POST /api/vaults` `{ name, currency, members: ["usr_1","usr_2","usr_3"] }` | `{ name, currency, members: [userIds], threshold? }`; the creator is added as Admin and isn't listed | the spec doesn't say whether the creator is in the list; an explicit threshold (ADR-V001) |
| Response `{ vault_id: "vlt_1", threshold: 2, balance: 0.00 }` | the whole vault: `id`, `status`, `threshold`, `iban`, `balance` (`null` until Active), `members` | camelCase and UUIDs (ADR-M002, ADR-M003); there's no account before finalize |
| SCR-15 "Initial Dep.: EUR 300" | no initial deposit | deposits are transfers to the vault IBAN, which exists only after finalize |
| SCR-16 two steps, but §9.2 lists only `POST /api/vaults` | `invitations`, `accept`, `decline`, `finalize` routes | the spec's own flow needs them |
| §9.1 403 "not a vault member" | 404 for vaults you aren't in; 403 only for a member who isn't the admin | don't reveal that a vault exists |
| No GET routes | `GET /api/vaults`, `GET /api/vaults/{id}` | SCR-05 and SCR-17 show vaults and their balances |
| §9.1 "no custom error codes" | problem details with `code` | ADR-M018 |
| Fig. 15: no vault table; `WithdrawalRequest.vault_id` → `Account` | `vaults.vaults` with `account_id` and `iban` | members, threshold and status need their own row; the money stays in the account |
| `euroglobe.sql` `vaults.balance`, `owner_id`, `required_signatures`, INT ids | no balance column (read from the account), `created_by`, `threshold`, uuid | one source of truth for money; §11.3 naming; ADR-M003 |
| `euroglobe.sql` `vault_members.id` and `UNIQUE (vault_id, user_id)` | primary key `(vault_id, user_id)` | the pair is already unique |
| `euroglobe.sql` `vault_members.joined_at` | `invited_at`, `responded_at`, `status` | invitations (ADR-V001) |

## Alternatives considered

| Option | Why not |
|---|---|
| **Keep the balance in the vault table** (`euroglobe.sql`) | Two sources of truth for money. Deposits by bank transfer couldn't reach it. |
| **Call `IAccountService` now: `CreditAsync` / `DebitAsync` on a member's account** | There's no account to call: one can't be opened. Using a member's personal account mixes group money with private money. |
| **Pay out with `TransferAsync`** | The reserved money blocks it, and it needs the owner's TOTP, not the approvers'. |
| **Add the methods to Contracts ourselves** | Contracts and the accounts module are member 2's (team rule). |
| **Let the vault service catch the accounts module's exceptions directly** | The service and the chain would depend on the accounts module's error codes; the gateway keeps that in one place. |

## Consequences

- Good:
  - Vault money is real: deposits arrive by transfer, payouts reach the recipient, and both appear in the accounts module's ledger.
  - The swap from the in-memory gateway changed one registration; the vault service and chain didn't change.
- Bad / costs:
  - The group account belongs to the vault creator, so it appears in the creator's account list (and so, likely, in their dashboard totals); the other members don't see it there.
  - The vault's and the accounts module's databases are saved separately: a vault saved without its account, or the reverse, is possible after a crash (ADR-V005, ADR-V006).
  - `ReleaseAsync` in the accounts module throws a plain `InvalidOperationException` when releasing more than is reserved; that isn't caught here and becomes a 500.
- Follow-ups:
  - Ask member 2 whether group accounts should be left out of the owner's account list and dashboard, and to make over-release an `AccountOperationException`.
