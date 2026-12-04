# ADR-A002: Accounts and the ledger in PostgreSQL

- **Status:** Proposed
- **Date:** 2026-12-04
- **Area / owner:** Accounts / member 2
- **Spec deviation:** Partly. The spec's data model (Fig. 15) and `euroglobe.sql` keep accounts in one shared MySQL schema with INT keys; we follow ADR-M001 instead.

## Context

- Spec §2.1 Must #2: "Core ledger functionality enabling account management across multiple currencies". §3.4: transaction ledgers must be tamper-proof.
- `euroglobe.sql` has `accounts` (INT id, CHECKING/SAVINGS, no currency) and `transactions` (DEPOSIT, WITHDRAWAL, CARD_PAYMENT, TRANSFER, ROUND_UP).
- Our evaluation (`Evaluation.pdf`, criterion 7) notes the SQL file contradicts Fig. 15 (INT vs UUID keys, account types, no currency column).
- ADR-M001: one DbContext and one PostgreSQL schema per module.
- Until now accounts lived in memory and were lost on restart; a transfer wrote its balances and ledger entries in separate steps.

## Decision

- **Schema `accounts`** (`AccountsDbContext`, own migrations history table, snake_case, `uuid` ids, `numeric(19,2)` money, `timestamptz`):
  - `accounts`: owner, IBAN (unique), currency, type (`Individual` / `Group`), balance, reserved amount, status, `last_ledger_sequence`.
  - `transactions`: the ledger. Signed amount (negative = money out), type, currency, description, counterparty IBAN, reference, time, and `sequence` (1, 2, 3… per account; unique with `account_id`).
  - No foreign keys to other schemas; other modules keep only the account id (ADR-M001).
- **The ledger is insert-only.** Entries are never updated or deleted; a correction is a new entry.
- **One save per operation.** Ledger entries are added first and saved together with the account update, so a transfer (both balances, both entries) or a card payment (all its lines) is stored completely or not at all.
- **Ledger order is set in code**: EF Core writes the rows of one save in key order, not in the order they were added, so neither the random ids nor an identity column keep the order.
- **Concurrency:** PostgreSQL `xmin` is the row version of an account; a write based on stale data fails with `CONCURRENT_UPDATE` (409, ADR-A001). The in-process lock in `AccountService` stays: it protects the in-memory mode and prevents conflicts within one app instance; `xmin` covers several instances.
- **Without `ConnectionStrings:EuroGlobe`** the module keeps its in-memory repositories, so the API still starts without a database (ADR-J005).
- Apply the migration with:
  `dotnet ef database update --project src/EuroGlobe.Accounts --startup-project src/EuroGlobe.Api --context AccountsDbContext`

## Alternatives considered

| Option | Why not |
|---|---|
| Follow `euroglobe.sql` (MySQL, INT keys, CHECKING/SAVINGS) | Contradicts Fig. 15 and our other modules (PostgreSQL, UUIDs, ADR-M001); has no currency column. |
| Store only the ledger and compute balances from it | Every balance read would sum the history; the stored balance plus the ledger is simpler and fast. |
| Pessimistic `SELECT … FOR UPDATE` on every operation | The in-process lock already serialises one instance; optimistic `xmin` is enough for the rare cross-instance case. |
| Identity column for ledger order | Not reliable when several entries are saved at once (see above). |

## Consequences

- Good: balances and history survive restarts; money movements are atomic; stale writes are refused.
- Bad / costs: one more migration to apply per developer database; a `CONCURRENT_UPDATE` must be retried by the caller.
- Follow-ups: audit entries are written after the save by the audit log (member 1's stored log, PR #28), not in the same transaction.
