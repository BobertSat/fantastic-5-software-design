# ADR-S005: Append-only, hash-chained audit log in PostgreSQL

- **Status:** Proposed
- **Date:** 2026-12-03
- **Area / owner:** Identity & Security / member 1 (every module writes to it)
- **Spec deviation:** Gap filled (the spec requires the log but defines no entity, format or mechanism)

## Context

- Spec (`first-lab-assignment.pdf`) §3.4: "All financial operations, administrative overrides, and system state transitions must be committed to an append-only, tamper-proof audit log."
- Our evaluation (`Evaluation.pdf`), criterion 4: "The 'immutable audit log' has no entity in the data model."
- Our commitments (`EuroGlobe Bank Implementation.pdf`): "Append-only log of state changes and money movements."
- `IAuditLog.LogAsync(userId, action, entityType, entityId, details)` is in Contracts and already called by Accounts, Mortgages, Leasing, Vaults and Identity. Until now the only implementation was `ConsoleAuditLog` in the Accounts module, which prints and keeps nothing.

## Decision

**Storage.** Table `audit.audit_entries` in its own schema with its own `AuditDbContext` (ADR-M001):

| Column | Type | Notes |
|---|---|---|
| `sequence` | `bigint` identity (always) | Assigned by the database, strictly increasing; the order of the chain |
| `user_id` | `uuid` null | Who did it (null for the system or an unknown login) |
| `action`, `entity_type`, `entity_id` | `varchar(100)` | As passed to `LogAsync` |
| `details` | `text` null | Free text |
| `occurred_at` | `timestamptz` | From `IClock`, like the rest of the business data; truncated to microseconds so the stored value hashes the same |
| `previous_hash`, `hash` | `char(64)` | See below |

A separate DbContext means writing an audit entry never saves another service's pending changes by accident.

**Append-only, enforced by the database.** The migration adds a trigger that raises an error for every `UPDATE`, `DELETE` and `TRUNCATE` on the table, whatever client or tool is used.

**Tamper-evident (hash chain).** Each entry stores `hash = SHA-256(previous_hash, user_id, action, entity_type, entity_id, details, occurred_at)` over a JSON array (so field boundaries can't be shifted). The first entry's previous hash is 64 zeros. Changing or deleting any entry behind the trigger's back (e.g. a superuser disabling it) breaks the chain from that entry on. `IAuditTrail.VerifyAsync()` recomputes the whole chain and returns the first broken entry.

**Ordering under load.** `PostgresAuditLog` writes inside a transaction holding `LOCK TABLE ... IN EXCLUSIVE MODE`: readers continue, writers take turns, so no two entries ever share a predecessor.

**Who gets it.** `AddIdentityModule()` replaces the console log with `PostgresAuditLog` **only when `ConnectionStrings:EuroGlobe` is set**. Teammates' in-memory API tests (no database) keep the console log. Tests that want to inspect entries keep registering their own recording fake in `ConfigureTestServices`, which wins.

**Viewing it.** Demo/admin endpoints behind `Demo:EnableAdminEndpoints` (Development only, ADR-J006), since there is no admin role yet:
- `GET /api/admin/audit?userId=&take=`: newest entries first (default 50, max 500).
- `GET /api/admin/audit/verify`: `{ valid, entriesChecked, firstBrokenSequence }`.

**Failure behaviour.** If the audit write fails, the exception reaches the caller. The spec says financial operations *must* be logged, so silently losing an entry is worse than a failed request.

## Alternatives considered

| Option | Why not |
|---|---|
| **Keep the console log** | Nothing is kept: no audit trail at all. |
| **Table in the `identity` schema / `IdentityDbContext`** | Sharing the context would save Identity's pending changes whenever any module logs something. |
| **Append-only by convention only (no trigger)** | "Tamper-proof" would depend on every developer and tool behaving. The trigger costs one migration. |
| **Trigger only, no hash chain** | A superuser can disable triggers; without the chain the change would be invisible. |
| **Per-entry signature with a secret key (HMAC)** | Stronger against someone who can also recompute SHA-256 hashes, but needs key management (HSM per §3.4). Can be added on top later by signing the latest hash. |
| **An external log store (Kafka, cloud audit service)** | Infrastructure we don't have in this project. |

## Consequences

- Good:
  - The spec's "append-only, tamper-proof" requirement is met and demonstrable: the database refuses changes, and `verify` proves nothing was altered.
  - Every module's existing `LogAsync` calls start being kept, without changing their code.
- Bad / costs:
  - One writer at a time: fine for this project's load, a bottleneck at high volume (a batched or partitioned chain would be the next step).
  - Removing the newest entries (cutting the tail) isn't detected by the chain alone; the trigger prevents it, and periodically noting the latest hash elsewhere would close it.
  - Local databases need the new migration: `dotnet ef database update --project src/EuroGlobe.Identity --startup-project src/EuroGlobe.Api --context AuditDbContext`.
- Follow-ups:
  - A real admin role, then move the admin endpoints out of demo mode.
  - Accounts (member 2): `ConsoleAuditLog` can stay for in-memory tests or be deleted.
