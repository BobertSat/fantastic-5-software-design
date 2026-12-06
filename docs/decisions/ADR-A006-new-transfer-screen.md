# ADR-A006: `[ + New Transfer ]` opens our own transfer screen

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Accounts / member 2 (dashboard: member 5)
- **Spec deviation:** Gap filled (the spec has the button but no screen behind it)

## Context

- Spec (`first-lab-assignment.pdf`) §2.1 Must #2: "Multi-Currency Basic Accounts and Instant Transfers". SCR-05 shows a `[ + New Transfer ]` button, but no SCR describes the transfer screen.
- Our commitments (`EuroGlobe Bank Implementation.pdf`): instant transfers are Must Have, and transfers are confirmed with an authenticator code (2FA/SCA).
- The API already exists: `POST /api/accounts/{id}/transfers` with `{ toIban, amount, currency, totpCode }` (ADR-A004).

## Decision

- `[ + New Transfer ]` on the dashboard opens `/transfers/new` (ADR-F001 frontend).
- The screen has one form: from-account (my accounts, with the available balance), recipient IBAN, amount, and the code from the authenticator app. The currency is the from-account's currency (ADR-A003: no conversion).
- After sending it shows the amount, the recipient, the transfer id and status, and a link to the account's transactions. API errors are shown as the API returns them (ADR-A001).
- The code field is cleared after every attempt, because a code works only once.

## Alternatives considered

| Option | Why not |
|---|---|
| A summary/confirm step before sending | The authenticator code already confirms the transfer; not Must Have. |
| Transfer form inside the dashboard | The dashboard belongs to member 5 and stays a read-only overview. |
| A currency field | Accounts are single-currency and there is no FX (ADR-A003); the API would reject a mismatch. |

## Consequences

- Good: the Must Have transfer can be done in the app, not only through `Accounts.http`.
- Bad / costs: no saved recipients or confirm step.
- Follow-ups: none planned.
