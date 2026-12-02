# Architecture Decision Records

We record every architecture/design decision here, including:

- deviations from the EuroGlobe spec (`first-lab-assignment.pdf`),
- gaps in the spec that we fill,
- parts of the spec we disagree with.

Each ADR cites the spec section/figure/screen and, where relevant, the point in our `Evaluation.pdf`.

## How to add one

1. Copy [`_template.md`](_template.md) to `ADR-<prefix><###>-<slug>.md`. Number them in order within the prefix.
2. Fill in Status, Context, Decision, Alternatives, Consequences and Spec deviation.
3. Add a row to the index below in the same PR as the code that introduces the decision.

Prefixes in use: **J** = background jobs (shared infrastructure), **M** = Smart Mortgage, **L** = Leasing. Other modules can add their own letter.

## Index

| ADR | Title | Status | Spec deviation |
|---|---|---|---|
| [J001](ADR-J001-own-job-scheduler.md) | Our own lightweight recurring-job scheduler | Accepted | Gap filled |
| [J002](ADR-J002-iclock-and-simulated-clock.md) | `IClock` in Contracts (with a simulated clock), not `TimeProvider` | Accepted | Gap filled |
| [J003](ADR-J003-advisory-lock-overlap-guard.md) | PostgreSQL advisory lock as the cross-instance overlap guard | Proposed | Gap filled |
| [J004](ADR-J004-ci-coverage-gate.md) | CI coverage gate for Part 3 (jobs + mortgages) | Proposed | No |
| [J005](ADR-J005-dev-db-and-scheduler-default.md) | Scheduler off by default in Development; local Postgres per developer | Proposed | Gap filled |
| [J006](ADR-J006-demo-admin-endpoints.md) | Demo/admin endpoints, Development only and switched off by default | Proposed | Yes |
| [M001](ADR-M001-dbcontext-and-schema-per-module.md) | One DbContext and one PostgreSQL schema per module | Proposed | Yes |
| [L001](ADR-L001-leasing-contract-states.md) | Leasing contract states: Draft, Active, Rejected, Closed | Proposed | Yes |
| [L002](ADR-L002-monthly-fee-formula.md) | Monthly leasing fee formula and default pricing parameters | Proposed | Gap filled |
| [L003](ADR-L003-approval-facade-and-mocked-partners.md) | Approval facade with mocked insurer and dealer | Proposed | Gap filled |
| [L004](ADR-L004-leasing-api-and-placeholders.md) | Leasing API, identity and KYC placeholders, and down payment and first payment at approval | Proposed | Yes |
| [L005](ADR-L005-monthly-billing-job.md) | Monthly leasing billing job | Proposed | Gap filled |
