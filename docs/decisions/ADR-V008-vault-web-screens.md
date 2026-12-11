# ADR-V008: Vault web screens (SCR-15 to SCR-20)

- **Status:** Proposed
- **Date:** 2026-12-11
- **Area / owner:** Web frontend, shared vault screens / member 4 (frontend conventions: ADR-F001, layout as ADR-M024 and ADR-L008)
- **Spec deviation:** Yes. Members are invited by id, and there is no initial deposit on SCR-15.

## Context

The spec draws SCR-15 (create), SCR-16 (invite co-signers and finalize), SCR-17 (vault ledger), SCR-18 (withdrawal request), SCR-19 (approve or reject) and SCR-20 (result), Table 8.5. The API is ADR-V002 and ADR-V005. Two things it doesn't have:

- **a user lookup.** Invitations take a user id (ADR-V001), and `VaultView` has ids, no names. `VaultService.InviteAsync` can't check that an id belongs to anyone, because no contract offers that; any well-formed id is accepted as Invited.
- **an account before finalizing.** The group account is opened by finalize (ADR-V002), so a Forming vault has no IBAN.

## Decision

- **Routes:** `/vaults` lists the user's vaults and open invitations, and is the "Vaults" nav link. `/vaults/new` is SCR-15. `/vaults/{id}` shows **what the vault's state allows** (ADR-V001), as ADR-L008 does for leases: Forming is SCR-16, Active is SCR-17.
- **Code layout** as ADR-M024: API calls and types in `src/api/vaults.ts`, screens in `src/pages/vaults/`; the shared files get one route block and one nav link each.
- **Inviting by id:**
  - `/vaults` shows "Your member id" (from `GET /api/users/me`) with a Copy button and one line saying to send it to the vault admin.
  - The invite field and SCR-15's list check **the id's format only**. A well-formed id is invited and shown as "Invited (waiting for them to accept)".
  - A wrong but well-formed id becomes an invitation nobody accepts. Finalize closes it as Declined, like any unanswered invitation. The hint under the field says to check the id. This stays so until Identity offers a lookup.
  - In member lists the signed-in user is "You"; everyone else is "Member" and the first 8 characters of the id, with the full id on hover.
- **SCR-15:** name, currency fixed at EUR, approvals needed (2 to 10, default 2), and member ids to invite (optional). No initial deposit: the vault has no account yet. Once it is Active, SCR-17 shows its IBAN to transfer money to.
- **SCR-16:** the members and their status. The admin invites and finalizes; an invitee accepts or declines. Finalize is off, with the reason, until at least 3 members have accepted and the threshold is no higher than that. The API checks both again.
- **Texts are for customers:** known error codes get their own message; anything else shows the API's message.

## Differences from the spec

| Spec | Ours | Why |
|---|---|---|
| SCR-16 invites by e-mail | by member id, shown on the invitee's `/vaults` page | no user lookup in Contracts (ADR-V001) |
| SCR-16 shows members' names | "You" or "Member 3f1c2a4e" | `VaultView` has ids only |
| SCR-15 "Initial deposit" | a transfer to the vault's IBAN once it is Active | the group account is opened by finalize (ADR-V002) |

## Alternatives considered

| Option | Why not |
|---|---|
| Ask Identity for a lookup contract first | Module 1's code; the screens would wait on it. The id flow works today and the field changes when the lookup arrives. |
| Store a nickname per member in the vault | A backend change for a workaround; names belong to Identity. |

## Consequences

- Good: every rule shown on screen is checked again by the API; nothing new in the backend.
- Bad / costs: members swap ids outside the app, and a mistyped id is only noticed when nobody accepts.
