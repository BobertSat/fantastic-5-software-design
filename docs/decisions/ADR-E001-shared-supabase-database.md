# ADR-E001: Shared Supabase database: session pooler, secrets and one-command migrations

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Environment & database setup / member 5 (team lead), affects everyone
- **Spec deviation:** Gap filled. The spec defines no environments or database hosting.

## Context

- ADR-J005: each developer uses a local Docker PostgreSQL day-to-day; **Supabase** is the shared integration and demo
  database, and exactly one instance runs the scheduler against it. ADR-M001: one database, one schema per module,
  one connection string `ConnectionStrings:EuroGlobe`.
- Nothing in the repository set Supabase up yet: no place for the password, no agreed connection settings, and
  creating the tables meant running `dotnet ef database update` for each of 8 DbContexts in the right projects.
- Supabase offers three ways in: a direct connection (IPv6-only on the free plan), a **transaction pooler** (port
  6543) and a **session pooler** (port 5432). The free plan's pooler has only a few server connections for the team.
- The job scheduler's overlap guard (ADR-J003) uses `pg_try_advisory_lock`, a **session-level** lock held on one
  connection for the whole run. Investments uses `pg_advisory_xact_lock`, which is transaction-level (ADR-I008).

## Decision

- **Session pooler, port 5432**, with `SSL Mode=Require`, `Maximum Pool Size=2` and `Connection Idle Lifetime=60`.
  - Session-level advisory locks keep working (the transaction pooler would give each statement a different server
    connection, so the job lock would silently fail).
  - Works over IPv4.
  - A small pool per API instance, so five developers and the demo instance fit in the free plan's pool.
- **The connection string is a secret.** It lives in **User Secrets** (`UserSecretsId` in `EuroGlobe.Api.csproj`;
  VS: right-click the project → Manage User Secrets) or the `ConnectionStrings__EuroGlobe` environment variable.
  Never in `appsettings*.json`, `.http` files or the repository.
- **`dotnet run --project src/EuroGlobe.Api -- --migrate`** applies every module's migrations and exits
  (`DatabaseMigrator`):
  - it finds every `DbContext` in the EuroGlobe assemblies the API references, so a new module needs no change here;
  - each module's own migrations and `__EFMigrationsHistory` in its schema, as before (ADR-M001);
  - repeatable: up-to-date modules are untouched; without a connection string it exits with code 1 and a clear message;
  - it never starts the web server or the scheduler.
- **Process:** whoever merges a PR with a migration runs `--migrate` against Supabase from an up-to-date `main`.
- How-to for the team: `docs/database/how-to-use-supabase.md`.

## Alternatives considered

| Option | Why not |
|---|---|
| Transaction pooler (6543) | Breaks the scheduler's session advisory lock (ADR-J003) without an error. |
| Direct connection | IPv6-only on the free plan; unreachable from many networks. |
| Migrate automatically on startup | Every developer's API (on any branch) would change the shared schema; a feature branch's migration would land in Supabase before review. |
| `dotnet ef database update` per context | 8 commands with the right `--project`/`--context` each; easy to forget one. |
| Connection string in `appsettings.Development.json` (gitignored) | Works, but one wrong `git add -f` or a copied file leaks it; User Secrets live outside the repository. |

## Consequences

- Good:
  - Setting up Supabase is: paste one string into User Secrets, run one command.
  - The password never enters the repository.
  - Job locks work the same on Supabase as on local Docker.
- Bad / costs:
  - Few connections per instance: under load requests may wait for a connection. Fine for a demo; a real deployment
    would get a bigger plan.
  - Someone has to remember to run `--migrate` after merging a migration.
- Follow-ups:
  - Automated test for `--migrate` in `EuroGlobe.Api.Tests` (after PR #46 adds that project).
  - The demo deployment (API with the scheduler on + the frontend), see the frontend plan.
