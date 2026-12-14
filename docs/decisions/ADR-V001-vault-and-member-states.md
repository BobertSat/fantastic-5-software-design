# ADR-V001: Vault and member states, and the approval threshold

- **Status:** Proposed
- **Date:** 2026-12-02
- **Area / owner:** Shared Vaults / member 4
- **Spec deviation:** Yes. The quorum is a per-vault setting, not a fixed 2-of-3.

## Context

- Spec (`first-lab-assignment.pdf`):
  - Story 2: "a minimum of 3 linked members during creation" and a "2 out of 3" rule.
  - §4.3: "a strict quorum of 2 signatures out of a total of 3 members".
  - SCR-15 and SCR-16 show a two-step creation: name the vault, invite co-signers, then "Finalize Vault Creation". Table 8.5 binds that button to "Enforces 3-member minimum rule".
  - §9.3: `POST /api/vaults` returns a `threshold`; §11.3 defines Threshold as "Minimum approvals needed".
- `euroglobe.sql`: `vaults(owner_id, required_signatures DEFAULT 2, status ACTIVE|CLOSED)` and `vault_members(role OWNER|MEMBER, joined_at)`.

So the spec has a fixed 2-of-3 rule, an API that returns a threshold, and a creation flow in which invited members haven't agreed yet. Nothing says what an invitation looks like or when the 3-member rule applies.

## Decision

**Vault states:** `Forming` → `Active`.
- A new vault is `Forming`. Its creator is its `Admin` and is already `Active`.
- `Finalize` makes it `Active` and stores its group account (ADR-V002). There is no way back, and closing a vault is out of scope.

**Member states:** `Invited` → `Active` or `Declined`.
- Members are invited by user id, at creation (`members`) or later.
- Only the invited user can accept or decline their own invitation.
- A declined user can be invited again (back to `Invited`).
- When the vault is finalized, unanswered invitations are closed as `Declined`: nobody can join an active vault.

**Who may do what:**

| Action | Allowed for | While | Otherwise |
|---|---|---|---|
| Invite | the Admin | `Forming` | non-admin member 403 `NOT_VAULT_ADMIN`; not a member 404; wrong state 409 `INVALID_VAULT_STATE` |
| Accept / decline | the invited user | `Forming` | no invitation 404; already answered 409 `INVITATION_NOT_OPEN`; wrong state 409 |
| Finalize | the Admin | `Forming` | as for invite |

**Rules:**
- At most `Vaults:MaxMembers` members (default 10), counting everyone who isn't Declined; otherwise 422 `MAX_MEMBERS_REACHED`.
- No duplicates: 409 `ALREADY_MEMBER`.
- Finalize needs **at least 3 Active members** (422 `NOT_ENOUGH_MEMBERS`) and **2 ≤ threshold ≤ Active members** (422 `THRESHOLD_TOO_HIGH`).

**Threshold:** set at creation (`threshold`, default `Vaults:DefaultThreshold` = 2). It must be between 2 and `MaxMembers` when the vault is created, and it is checked against the Active members again at finalize. That allows a vault to be created first and filled with invitations later.

## Differences from the spec

| Spec | Ours | Why |
|---|---|---|
| Fixed 2-of-3 quorum (Story 2, §4.3, SCR-15) | `threshold` per vault, default 2 | the §9.3 API returns a `threshold`, and §11.3 defines it; 2-of-3 is our default |
| Minimum 3 members "during creation" (Story 2a, §11.1) | minimum 3 **Active** members at finalize | Table 8.5 puts the rule on the "Finalize" button; invited members haven't agreed yet |
| No vault status in the API; `euroglobe.sql` `status ACTIVE/CLOSED` | `Forming` / `Active` | invitations need a phase before the vault is usable; closing is out of scope |
| `euroglobe.sql` `role OWNER/MEMBER`, `joined_at` | `Admin`/`Member`, plus `status`, `invited_at`, `responded_at` | SCR-16 says "Member 1 (Admin)"; invitations must be tracked |
| `euroglobe.sql` `owner_id`, `required_signatures` | `created_by`, `threshold` | §9.3 and §11.3 call it threshold |
| SCR-16 invites by e-mail | by e-mail or by user id; the vault stores ids | **Updated 2026-12-14:** the e-mail is turned into a user id with Identity's `IUserDirectory` (ADR-S008); ids still work as in §9.3 |

## Alternatives considered

| Option | Why not |
|---|---|
| **Hard-coded 2-of-3** | Contradicts the API's `threshold` and blocks a 4-member vault with a quorum of 3. |
| **Require 3 members in the create request** | The invitees haven't agreed. A vault could become active with people who never said yes. |
| **Check the threshold only at creation, against the invitee list** | A vault couldn't be created first and filled later, and declines would make it wrong anyway. |
| **Leave open invitations open after finalize** | They would show up in "my vaults" forever with no way to act on them. |

## Consequences

- Good:
  - Every rule is a guarded method on `Vault` with a test, and each refusal has a code.
  - 2-of-3 works out of the box, and other quorums are possible.
- Bad / costs:
  - Members can't leave and vaults can't be closed yet.
  - A user who declined can be invited again, which an admin could use to nag.
