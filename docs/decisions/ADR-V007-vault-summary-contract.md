# ADR-V007: `IVaultSummaryService`, the vaults on the SCR-05 dashboard

- **Status:** Proposed. The shape is open to member 5's review.
- **Date:** 2026-12-10
- **Area / owner:** Contracts / member 4 (implements it), member 5 (uses it on the dashboard)
- **Spec deviation:** Gap filled (SCR-05 shows vault balances, but no interface provides them)

## Context

SCR-05 lists group accounts in the composite balance ("Flat Vilnius Vault (GroupAccount #LT99..402): EUR 1,230.00") and has a "[ Shared Vaults ]" button (Table 8.2: `GroupAccount.id, VaultMember`, leads to SCR-17). A co-signer also needs to see that a withdrawal waits for their signature (SCR-19 is a push alert in the spec; we only log notifications, ADR-V005). The Dashboard reads other modules only through `EuroGlobe.Contracts` (ADR-D001).

## Decision

- `IVaultSummaryService.GetSummariesAsync(userId)` returns `VaultSummary(VaultId, Name, Status, Balance, AvailableBalance, PendingWithdrawals, AwaitingMyVote, AccountId, Iban)`, in the style of `IMortgageSummaryService` (ADR-M022). `Status` is a string.
- **Only vaults where the user is an Active member.** An open invitation isn't membership yet; declined vaults are gone for that user.
- **Balances** come from the group account through the vault's account gateway (ADR-V002). They are null while the vault is Forming, and null (with a warning) when the account can't be read, so one broken account doesn't hide the other vaults.
- **`PendingWithdrawals`** counts Pending requests whose expiry time hasn't passed by `IClock`, so a request the expiry job (ADR-V006) hasn't reached yet doesn't show as open. **`AwaitingMyVote`** counts those the user hasn't voted on; the requester's own request never counts, because creating it is their approval.
- **`AccountId` and `Iban`** are the group account's (null while Forming), so the dashboard can add the vault to a member's composite balance without counting it twice for the creator (ADR-A005).
- No currency field: vaults are EUR only (ADR-V001).
- Registered by `AddVaultsModule`. Wiring it into `GET /api/dashboard` is member 5's.

## Alternatives considered

| Option | Why not |
|---|---|
| The dashboard reads group accounts from `IAccountService` | It would show balances, but not the vault's name, members or open requests. |
| Return the withdrawal requests themselves | More than a card needs; the vault pages have them. |

## Consequences

- Good: member 5 can show vault balances and "waiting for your signature" without touching our code or tables.
- Bad / costs: one account read per Active vault (two calls each); fine for a handful of vaults.
