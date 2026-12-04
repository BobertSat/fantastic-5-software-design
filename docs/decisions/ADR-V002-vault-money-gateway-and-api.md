# ADR-V002: Vault money in a group account, the temporary gateway, and the vault API

- **Status:** Proposed. The gateway part is superseded once Contracts adds the two methods below.
- **Date:** 2026-12-02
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

`IAccountService` in Contracts lacks two things the vault needs:
1. **Opening a group account from another module.** Only the accounts module's own `AccountManagementService.CreateAsync(userId, currency, AccountType.Group)` can do it, and it isn't in Contracts.
2. **Paying out reserved funds without the owner's TOTP.**
   - `TransferAsync` runs the transfer chain. `BalanceHandler` checks the **available** balance, so the money a withdrawal reserved blocks its own payout.
   - `ScaHandler` checks the TOTP of the **account owner**. A vault payout is authorised by the approvers' TOTPs instead (ADR-V005).

## Decision

**Money:**
- The vault module defines `IVaultAccountGateway` with exactly what it needs:
  - `OpenGroupAccountAsync(ownerId, currency)` → `(accountId, iban)`;
  - `GetBalanceAsync` and `GetAvailableBalanceAsync`;
  - `ReserveAsync` and `ReleaseAsync`;
  - `TransferReservedAsync(accountId, toIban, amount, reference)`.
- Failures are a `VaultAccountException` with a code (`ACCOUNT_NOT_FOUND`, `INSUFFICIENT_FUNDS`, `INVALID_AMOUNT`). The vault service turns them into 422 `VAULT_ACCOUNT_UNAVAILABLE`, or 422 `INSUFFICIENT_FUNDS` for withdrawals.
- Every payout carries `reference` = the withdrawal request id, so the payment can be traced back to its request.
- **Temporary implementation: `InMemoryVaultAccountGateway`** (singleton), registered by default with `TryAdd`. It keeps balances and reservations in memory, with the same rules as `IndividualAccount` (reserve needs available funds; release can't exceed the reserved amount).
- **The two missing Contracts methods** (a request to member 2):
  1. open a group account, for example `Task<AccountSummary> OpenGroupAccountAsync(Guid ownerId, string currency)`;
  2. pay out reserved funds, for example `Task<Guid> TransferReservedAsync(Guid fromAccountId, string toIban, decimal amount, Guid reference)`. It lowers balance and reserved together and skips the owner's TOTP; the vault has already verified the approvers.
- When they arrive, an adapter over `IAccountService` implements `IVaultAccountGateway`. **Only the registration changes**; no vault code does.
- **Deposits:** members deposit with an ordinary bank transfer to the vault IBAN. That needs no vault code once the real account exists.
- Until then, a Development-only demo endpoint, `POST /api/admin/vaults/{id}/deposit { amount }`, funds an active vault through the in-memory gateway. It exists only with `Demo:EnableAdminEndpoints=true` (ADR-J006). With a real gateway it returns 404 `DEMO_FUNDING_UNAVAILABLE`.

**What the temporary gateway can't do:**
- receive real transfers (the accounts module doesn't know the vault IBAN);
- survive a restart (balances are then shown as `null`, and withdrawals are refused);
- deliver payouts to anyone (they are only recorded);
- appear in `GET /api/accounts` or the dashboard;
- be shared by several app instances.

**Current user:** `ICurrentUser` / `HttpCurrentUser`, the vault module's own copy of the mortgages placeholder (ADR-M017): the `sub` claim, plus `X-User-Id` in Development only. No KYC gate, because §11.1's KYC list doesn't include vaults.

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
| **No demo deposit** | A live demo couldn't show a withdrawal at all until the adapter exists. |

## Consequences

- Good:
  - The vault API and all its rules can be built, tested and demoed now.
  - Swapping in the real account is one registration.
- Bad / costs:
  - Until the adapter exists, vault money is not real: in memory, lost on restart, invisible to the accounts module and the dashboard.
  - The demo endpoint must not be mistaken for a real deposit path.
- Follow-ups:
  - Ask member 2 for the two methods.
  - Write `AccountServiceVaultGateway`, then remove the in-memory gateway and the demo endpoint.
