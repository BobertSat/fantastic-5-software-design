# ADR-A005: Composite totals per currency; vault money in a group account

- **Status:** Proposed
- **Date:** 2026-12-04
- **Area / owner:** Accounts / member 2 (vaults: member 4)
- **Spec deviation:** Yes. The spec uses "group account" for both the Composite pattern and shared vaults.

## Context

- Spec §6.6 (Fig. 11): the Composite pattern lets `IndividualAccount` and `GroupAccount` be used through one interface, e.g. to calculate a balance.
- SCR-05 shows a "COMPOSITE LIQUID BALANCE" over a user's individual and group accounts.
- SCR-15/SCR-17 bind a shared vault to `Account(type='group')`; ADR-V002 (member 4) keeps vault money in a group account in the accounts module.
- Our evaluation (`Evaluation.pdf`, criterion 5): "The Composite pattern says that a GroupAccount contains member accounts, while the vault has its own balance."

## Decision

- **Composite = a calculation.** `GroupAccount` (the Composite) groups `IAccount`s and sums them. `GET /api/accounts/balance` builds one `GroupAccount` per currency from the user's accounts and returns `[{ currency, balance }]`. It is not stored.
- **Vault = a real account.** A vault's money lives in an `IndividualAccount` with `Type = Group`, opened by `IAccountService.OpenGroupAccountAsync`. Money only leaves it through `TransferReservedAsync`, after the vault's signers approved (ADR-V002); `DebitAsync` and `TransferAsync` refuse it (ADR-A001 code `GROUP_ACCOUNT_DEBIT`).
- A vault's group account is owned by the vault creator, so it is part of the creator's composite total.

## Alternatives considered

| Option | Why not |
|---|---|
| Store `GroupAccount` with member accounts in the database | Nothing needs it except the total, which is cheap to compute. |
| Vault balance kept in the vault module | Money would live outside the bank's ledger (`euroglobe.sql`'s `vaults.balance`); rejected in ADR-V002. |
| Sum all currencies into one total | Needs FX rates (ADR-A003). |

## Consequences

- Good: the Composite pattern is used where it fits (totals), and vault money stays in the ledger and behind the signers.
- Bad / costs: "group account" means two things; this ADR is the reference.
