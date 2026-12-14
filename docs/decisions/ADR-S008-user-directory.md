# ADR-S008: User directory for invitations by e-mail

- **Status:** Proposed
- **Date:** 2026-12-11
- **Area / owner:** Identity & Security / member 1
- **Spec deviation:** Gap filled (SCR-16 invites by e-mail, but no endpoint or contract finds a user by e-mail)

## Context

The spec describes shared-vault invitations in two places that don't say the same thing:

- **SCR-16 "Member Invitations"** invites co-signers by e-mail: "Member 2: [ laura.m@euroglobe.lt ]", and shows
  members by name: "Member 1 (Admin): Jonas K.".
- **The §9.3 API example** sends member ids: `"members": ["usr_1","usr_2","usr_3"]`.

Both can be true: the screen takes an e-mail, the vault keeps user ids. What is missing is the step in between, and
the user data (e-mails and names) belongs to the Identity module. Until now the Vaults module invited by user id
(ADR-V001, "SCR-16 invites by e-mail | by user id | there is no user-lookup contract yet"), so the vault screens ask
for a 36-character member id and show members as "Member 22222222".

## Decision

Add `IUserDirectory` to `EuroGlobe.Contracts.Interfaces`, implemented by the Identity module:

```csharp
public interface IUserDirectory
{
    Task<DirectoryUser?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default);
}

public sealed record DirectoryUser(Guid UserId, string DisplayName);
```

- **`FindByEmailAsync`** returns only **Verified** users. Unknown, Pending and Rejected users all give `null`, so
  nobody can be invited before onboarding is finished (ADR-S004), and the caller can't tell these cases apart.
  The e-mail is normalised the same way as at registration (trimmed, lower case), so case and spaces don't matter.
- **`GetDisplayNamesAsync`** returns the SCR-16 short form, "Jonas K." (first name and the last name's initial), for
  the ids that are users; other ids are left out.
- **Only the short name leaves the module**, never the full name, the e-mail or the KYC status.
- **No HTTP endpoint.** The Vaults module calls the contract on the server: its invite endpoint takes an e-mail, finds
  the user and stores the id as before. The vault data model and the §9.3 shape stay id-based.

## Alternatives considered

| Option | Why not |
|---|---|
| **A public `GET /api/users?email=…` lookup** | Anyone signed in could test which e-mails have an account at the bank (user enumeration), and the screen would need a second call before inviting. |
| **Keep inviting by member id** | Matches §9.3 but not SCR-16. Members would have to copy a 36-character id to each other. |
| **Return Pending users too** | They could be invited before KYC is done; a vault member must be a verified customer (spec §11.1). |
| **Return the full name** | SCR-16 shows "Jonas K.", and the short form is enough to recognise a co-signer without exposing more personal data. |

## Consequences

- The Vaults module invites by e-mail and shows member names (ADR-V001 and ADR-V008 updated). Its invite checks that the caller is the admin of a Forming vault before the lookup, so only that admin learns whether an e-mail belongs to a customer.
- A mistyped or unregistered e-mail and a not-yet-verified user look the same to the inviter ("not found").
- Tests: `UserDirectoryTests` (PostgreSQL: verified, Pending, Rejected, unknown and empty e-mails, case and spaces,
  names with unknown and repeated ids) and `UserDirectoryNameTests` (the short-name format).
