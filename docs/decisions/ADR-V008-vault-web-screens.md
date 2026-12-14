# ADR-V008: Vault web screens (SCR-15 to SCR-20)

- **Status:** Proposed
- **Date:** 2026-12-11
- **Area / owner:** Web frontend, shared vault screens / member 4 (frontend conventions: ADR-F001, layout as ADR-M024 and ADR-L008)
- **Spec deviation:** Yes. There is no initial deposit on SCR-15. (Members were invited by id until 2026-12-14; see the update below.)

## Context

The spec draws SCR-15 (create), SCR-16 (invite co-signers and finalize), SCR-17 (vault ledger), SCR-18 (withdrawal request), SCR-19 (approve or reject) and SCR-20 (result), Table 8.5. The API is ADR-V002 and ADR-V005. Two things it doesn't have:

- **a user lookup.** Invitations take a user id (ADR-V001), and `VaultView` has ids, no names. `VaultService.InviteAsync` can't check that an id belongs to anyone, because no contract offers that; any well-formed id is accepted as Invited.
- **an account before finalizing.** The group account is opened by finalize (ADR-V002), so a Forming vault has no IBAN.

## Decision

- **Routes:** `/vaults` lists the user's vaults and open invitations, and is the "Vaults" nav link. `/vaults/new` is SCR-15. `/vaults/{id}` shows **what the vault's state allows** (ADR-V001), as ADR-L008 does for leases: Forming is SCR-16, Active is SCR-17. `/vaults/{id}/withdraw` is SCR-18. `/vaults/{id}/withdrawals/{wid}` shows what the request's state allows (ADR-V003): Pending is SCR-19, Executed, Rejected and Expired are SCR-20.
- **Code layout** as ADR-M024: API calls and types in `src/api/vaults.ts`, screens in `src/pages/vaults/`; the shared files get one route block and one nav link each.
- **Inviting by id:**
  - `/vaults` shows "Your member id" (from `GET /api/users/me`) with a Copy button and one line saying to send it to the vault admin.
  - The invite field and SCR-15's list check **the id's format only**. A well-formed id is invited and shown as "Invited (waiting for them to accept)".
  - A wrong but well-formed id becomes an invitation nobody accepts. Finalize closes it as Declined, like any unanswered invitation. The hint under the field says to check the id. This stays so until Identity offers a lookup.
  - In member lists the signed-in user is "You"; everyone else is "Member" and the first 8 characters of the id, with the full id on hover.
- **SCR-15:** name, currency fixed at EUR, approvals needed (2 to 10, default 2), and member ids to invite (optional). No initial deposit: the vault has no account yet. Once it is Active, SCR-17 shows its IBAN to transfer money to.
- **SCR-16:** the members and their status. The admin invites and finalizes; an invitee accepts or declines. Finalize is off, with the reason, until at least 3 members have accepted and the threshold is no higher than that. The API checks both again.
- **SCR-17:** balance, available balance and what open requests reserve, the IBAN, the approvals needed, the requests (who asked, amount, reason, state, approvals out of required, time left) and the members who accepted. "Manage members" is a read-only list: the API invites only while Forming. Money comes in by a transfer to the IBAN.
- **SCR-18:** amount (with what's available), IBAN, reason and the authenticator code. Sending is the requester's approval and reserves the money (ADR-V003); the page says how many more approvals are needed within 24 hours. No beneficiary name, as in ADR-V005.
- **SCR-19:** the request, its votes and the time left.
  - A member who hasn't voted gets "Approve and sign" and "Reject", both needing the authenticator code (ADR-V005).
  - The requester gets only "Cancel request", which is a Reject vote (ADR-V003).
  - Someone who has voted gets no buttons, only how many approvals the request still waits for.
  - When the time is up, the buttons turn off; a 409 (expired, already voted, decided meanwhile) reloads the request.
- **SCR-20:**
  - Executed: the chain's three steps (Balance, Signatures, Payment) as OK, and where the money went.
  - Stopped by the chain: the steps from `failedStep` (ADR-V005), the ones before it OK, it "Failed", the ones after it "Not run", and the `failureReason`. Without `failedStep` only the reason is shown.
  - Rejected by a vote: who rejected it, or "Cancelled by the member who requested it". Expired: not enough approvals in 24 hours.
  - Every closed request says the reserved money was released, as the API does (ADR-V003).
- **Time left uses the browser's clock**, so the exact expiry time is shown next to it. In a demo on the simulated clock (ADR-J002) the two can differ; the server alone decides when a request has expired.
- **Texts are for customers:** known error codes get their own message; anything else shows the API's message.

## Update 2026-12-14: invitations by e-mail and member names (ADR-S008)

Identity now offers `IUserDirectory` (ADR-S008), so the "Inviting by id" part above is replaced:

- **SCR-15 and SCR-16 take e-mails**, as the spec draws them: `POST /api/vaults` accepts `memberEmails`, and `POST /api/vaults/{id}/invitations` accepts `{ "email": ... }`. The API finds each verified customer and stores their user id, so the vault data and the §9.3 id-based body stay as they were.
- An e-mail with no verified customer is a 400 field error (`memberEmails` or `email`) shown next to the field, not an invitation nobody can accept.
- The invite checks that the caller is the admin of a Forming vault **before** looking the e-mail up, so the endpoint can't be used to test which e-mails have an account.
- **Names:** `VaultMemberView.displayName` is SCR-16's "Jonas K."; member lists, invitations and the withdrawal pages show it, with "Member 3f1c2a4e" only when it can't be read. If the names can't be read the vault is still shown.
- The "Your member id" box with the Copy button is gone from `/vaults`.

## Differences from the spec

| Spec | Ours | Why |
|---|---|---|
| ~~SCR-16 invites by e-mail~~ | by e-mail since 2026-12-14 (update above) | was: no user lookup in Contracts |
| ~~SCR-16 shows members' names~~ | "Jonas K." since 2026-12-14 | was: `VaultView` had ids only |
| SCR-15 "Initial deposit" | a transfer to the vault's IBAN once it is Active | the group account is opened by finalize (ADR-V002) |
| SCR-17 "Manage members" | a read-only list of the members who accepted | members are invited only while Forming (ADR-V001) |
| SCR-18 beneficiary name | IBAN only | ADR-V005 |

## Alternatives considered

| Option | Why not |
|---|---|
| Ask Identity for a lookup contract first | Module 1's code; the screens would wait on it. The id flow works today and the field changes when the lookup arrives. |
| Store a nickname per member in the vault | A backend change for a workaround; names belong to Identity. |

## Consequences

- Good: every rule shown on screen is checked again by the API; nothing new in the backend.
- Bad / costs: members swap ids outside the app, and a mistyped id is only noticed when nobody accepts.
