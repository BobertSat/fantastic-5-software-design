# ADR-J007: Job registration is idempotent, and a job that can't be created is skipped

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Background-job infrastructure / member 3 (used by members 4 and 5)
- **Spec deviation:** No (the spec has no scheduler, ADR-J001)

## Context

Teammates' modules met two problems with the job infrastructure:
- **A job registered twice.** `AddRecurringJob<T>()` added a registration on every call, so a module added twice scheduled its job twice. The Investments module (member 5) works around this with a guard: "AddRecurringJob would register it twice".
- **One broken job stopped every job.** The registry reads each job's name and schedule by resolving the job once. If one job couldn't be created (typically its module has no connection string, so its DbContext throws), the whole job list failed, and with it the scheduler and the admin endpoints for every module. Leasing (ADR-L005) and Vaults (ADR-V006) both register their jobs only when a database is configured to avoid this.

## Decision

- **`AddRecurringJob<T>()` is idempotent.** A second call for the same job type does nothing.
- **The registry skips a job it can't create.** The error is logged ("Job X could not be created; it is not scheduled and can't be run") and the other jobs are listed, scheduled and runnable as usual. Each job is resolved in its own DI scope, so one failure can't leave a broken scope for the next.
- **Coding errors still fail loudly.** An invalid (non-kebab-case or too long) name, a duplicate name or a missing schedule still throws, because those are bugs to fix, not configuration.
- Teammates' existing guards are harmless and can stay or go; nothing has to change in their modules.

## Alternatives considered

| Option | Why not |
|---|---|
| **Keep it strict and document "register only with a database"** | Every job author has to remember it; three modules already wrote the same workaround. |
| **Skip invalid names too** | A misnamed job would silently never run. That is a bug the author should see at startup. |
| **Remove the guards in teammates' modules** | Their code, their call; the guards still work. |

## Consequences

- Good: a module that isn't configured can no longer break the jobs of the others; registering twice is safe.
- Bad / costs: a job that can't be created is only visible in the log (and missing from `GET /api/admin/jobs`), not as an error at startup.
