# ADR-V005: Withdrawal API, locking, notifications and a TOTP for every approver

- **Status:** Proposed
- **Date:** 2026-12-02. **Updated 2026-12-06:** payouts go through the real accounts module (ADR-V002); the double-payout risk below is solved. **Updated 2026-12-10:** the vote and read responses name the chain step that stopped a request (`failedStep`).
- **Area / owner:** Shared Vaults / member 4
- **Spec deviation:** Yes. See "Differences from the spec".

## Context

- Spec (`first-lab-assignment.pdf`):
  - §9.2 and §9.3: `POST /api/vaults/{id}/withdrawals` `{ amount, to_iban, reason }` → `{ withdrawal_id, status: "pending", approvals: 1, required: 2 }`, and `POST …/withdrawals/{wid}/approve` `{ decision: "approve" | "reject" }` → `{ status }`.
  - §9.5: "check member and funds; reserve, notify signers … If threshold reached: execute payment, mark executed. If expired (24h): mark expired, release funds, notify".
  - SCR-18: "Funds reserved immediately". SCR-19: "APPROVE & SIGN SCA" and "REJECT REQUEST". SCR-20 shows the chain's result.
  - §11.1: "Simultaneous approvals? Database lock prevents double execution". §11.5: "Double withdrawal: Locking + executed state".
  - §11.2: approvers are "Active members only", and "2FA/SCA Removed for academic scope".
- Our implementation plan (`EuroGlobe Bank Implementation.pdf`) signs financial commitments with a TOTP, as leasing does (ADR-L004).
- Fig. 15: `WithdrawalRequest(id, vault_id → Account, amount, status, approval_count)`. `euroglobe.sql` has only `vault_approvals(vault_id, user_id)`, unique per vault, and no withdrawal table.

## Decision

**Create** (`POST /api/vaults/{id}/withdrawals` `{ amount, toIban, reason, totpCode }`), in this order:
1. The caller must be an **Active member** (otherwise 404, see ADR-V002) of an **Active** vault (409 `INVALID_VAULT_STATE`).
2. **TOTP** through `IScaService` (403 `INVALID_TOTP`).
3. Valid fields (400) and not the vault's own IBAN (400).
4. `amount ≤ available` (422 `INSUFFICIENT_FUNDS`).
5. **Reserve** through the gateway. Its own check is atomic, so two requests at once can't take the same money.
6. Save `Pending` with the initiator's approval. If the save fails, the reservation is released again.
7. Audit `VAULT_WITHDRAWAL_REQUESTED`, notify the other Active members, and return 201 `{ id, status, approvals, required, expiresAt }`.

**Vote** (`POST …/withdrawals/{wid}/approve` `{ decision: Approve | Reject, totpCode }`), in one transaction:
1. The caller must be an Active member (404). Each approver signs with their own **TOTP** (403).
2. **`SELECT … FOR UPDATE` on the request row.** A second vote on the same request waits, then sees the outcome, so a request is paid out at most once. A request of another vault is 404 `WITHDRAWAL_NOT_FOUND`.
3. If it is still Pending but past `ExpiresAt`, it is **expired now** (funds released, audited, notified), and the vote gets 409 `WITHDRAWAL_EXPIRED`. No late vote can succeed, even before the expiry job runs (ADR-V006).
4. Domain rules (ADR-V003): 409 `INVALID_WITHDRAWAL_STATE` if it isn't Pending, 409 `ALREADY_VOTED` for a second vote.
5. **Reject:** `Rejected`, and the reservation is released. **The initiator may cancel their own request this way**, the only allowed second vote (ADR-V003); the audit entry says so.
6. **Approve** below the threshold: the vote is saved and the request stays `Pending`.
7. **Approve** reaching the threshold: the approval chain runs (ADR-V004).
   - Success: `Executed`; the payment's reference is the request id.
   - A stop: `Rejected` with `failureReason` "Link: reason", and the reservation is released.
8. Return 200 `{ status, approvals, required, failureReason, failedStep }`.

**`failedStep`** is `Balance`, `Signatures` or `Payment` when the chain stopped the request (SCR-20 shows the three links), and null otherwise, including a rejection by a member's vote. It is worked out from the stored `failureReason`, which starts with the stopping link's name, so it needs no column and older requests have it too. The request view (`GET` list and one) has it as well.

- Once money has moved (a reservation, payout or release), the save, commit, audit and notification no longer honour the request's cancellation token.
- If a release fails, the transaction is rolled back and the call returns 422 `VAULT_ACCOUNT_UNAVAILABLE`; the request stays `Pending`, and the expiry job tries again later.

**Read:** `GET …/withdrawals` lists the vault's requests, newest first; `GET …/withdrawals/{wid}` returns one, with its votes. Both are for Active members only.

**Notifications:** `IVaultNotifier.NotifyAsync(kind, vaultId, withdrawalId, recipients)` for `WithdrawalCreated` (the other Active members) and `WithdrawalExecuted` / `WithdrawalRejected` / `WithdrawalExpired` (all Active members).
- The default `LoggingVaultNotifier` only logs; it is a placeholder until there is a push channel.
- A failing notifier is logged and never undoes a result.

**Audit:** `VAULT_WITHDRAWAL_REQUESTED`, `…_APPROVED` (each vote), `…_REJECTED`, `…_EXECUTED`, `…_FAILED`, `…_EXPIRED`.

**Tables** (schema `vaults`):
- `withdrawal_requests(id, vault_id → vaults, requested_by, amount numeric(19,2), to_iban varchar(34), reason varchar(140), status varchar(20), created_at, expires_at, decided_at, failure_reason varchar(500))`, with indexes on `(status, expires_at)` for the expiry job and on `vault_id`.
- `withdrawal_approvals(request_id, user_id)` as the primary key (one vote per member and request), plus `decision` and `at`.

## Differences from the spec

| Spec | Ours | Why |
|---|---|---|
| Request `{ amount, to_iban, reason }` | `{ amount, toIban, reason, totpCode }` | camelCase (ADR-M002); the initiator signs too |
| Response `{ withdrawal_id: "wdr_1", status: "pending", approvals: 1, required: 2 }` | `{ id, status: "Pending", approvals, required, expiresAt }` | ADR-M002/M003; the SCR-17 countdown needs `expiresAt` |
| `/approve` body `{ decision: "approve" \| "reject" }` | `{ decision: "Approve" \| "Reject", totpCode }`; the lowercase spec values are accepted too | enum names; SCA per approver |
| Approve response `{ status }` | `{ status, approvals, required, failureReason, failedStep }` | SCR-19/20 show progress and the chain's result, and which link stopped it |
| §11.2 "2FA/SCA removed" | TOTP on create and on every vote | SCR-19 "APPROVE & SIGN SCA" and our implementation plan |
| §9.1 403 "not a vault member" | 404 | don't reveal vaults (ADR-V002) |
| No way to withdraw your own request | the initiator may cancel with a Reject vote | ADR-V003 |
| SCR-18 Beneficiary and Reference fields | `reason` only | §9.3 has `reason`; an IBAN payout doesn't need the beneficiary's name |
| SCR-20 "Tx Hash #0x…" | none; the payout reference is the request id | there's no blockchain; the reference is enough to trace it |
| No GET routes | `GET` list and one | SCR-17 lists active requests |
| Fig. 15 `WithdrawalRequest(id, vault_id → Account, amount, status, approval_count)` | `vault_id` → `vaults.vaults`; adds `requested_by`, `to_iban`, `reason`, `created_at`, `expires_at`, `decided_at`, `failure_reason`; no `approval_count` | votes, expiry and the payout target must be stored; the count comes from the votes |
| `euroglobe.sql` `vault_approvals(vault_id, user_id)` unique per vault | `withdrawal_approvals(request_id, user_id)` | approvals belong to a request; one per vault would allow only one approval ever |
| `euroglobe.sql`: no withdrawal table | `withdrawal_requests` | every flow in §9.5 needs it |
| §9.5 "notify signers" | `IVaultNotifier`, which only logs for now | there's no push channel yet |

## Alternatives considered

| Option | Why not |
|---|---|
| **Optimistic concurrency (row version)** | The second vote would be detected only when saving, after its payout had already happened. |
| **Lock the vault row instead of the request** | All requests of a vault would wait for each other; only votes on the same request need to. |
| **Reserve when the threshold is reached** | SCR-18 says "reserved immediately"; members would approve money that might be gone by then. |
| **No TOTP (as §11.2)** | Paying group money out on a click contradicts SCR-19 and our plan. |
| **Expire only in the job** | Between `ExpiresAt` and the next job run, a late vote could still pay out. |

## Consequences

- Good:
  - Double execution is impossible by construction, and a test proves it with two simultaneous approvals.
  - Every refusal has a code, and every outcome is audited.
- Bad / costs:
  - If the app crashes after the payout but before the commit, the money is paid and the request is still `Pending`. The accounts module pays a reference only once, so a retried vote can't pay twice. But the retry's balance check then finds the money no longer reserved: the chain stops, and releasing the amount fails (the accounts module throws a plain `InvalidOperationException`, see ADR-V002), so the call returns 500 and the request stays `Pending` until someone looks at it. The payment's reference (the request id) shows what happened.
