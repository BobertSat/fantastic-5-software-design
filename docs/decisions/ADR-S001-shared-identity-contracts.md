# ADR-S001: Shared current-user and KYC-status contracts

- **Status:** Proposed
- **Date:** 2026-12-03
- **Area / owner:** Identity & Security / member 1
- **Spec deviation:** Gap filled (the spec says nothing about how modules learn who is calling or whether KYC passed)

## Context

Every module needs two facts that the Identity module owns:

1. **Who is calling.** Spec §9: "Authentication uses a simple session token returned by /auth/login." The spec doesn't say how other modules read it.
2. **Whether the caller passed KYC.** Spec §11.1: "KYC incomplete? Accounts, mortgages, leasing, cards, transfers return 422."

While Identity didn't exist yet, three modules each made their own placeholder `ICurrentUser`: Mortgages (ADR-M017), Leasing and Vaults. Mortgages also made `IMortgageKycGate`. Without a shared contract, each module keeps its own copy, and the real login would have to be wired into every one separately.

## Decision

Add two interfaces to `EuroGlobe.Contracts.Interfaces`:

```csharp
public interface ICurrentUser
{
    Guid? UserId { get; }
}

public interface IKycStatusService
{
    Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken = default);
}
```

- `ICurrentUser.UserId` is `null` when nobody is signed in. Each module turns that into its own 401 error (ADR-M018 error format), so Contracts doesn't need any module's exception types.
- `IKycStatusService.IsVerifiedAsync` returns `true` only for a verified user. Unknown users are not verified.
- The Identity module will register the real implementations: `ICurrentUser` reads the `sub` claim of the login token, and `IKycStatusService` reads the user's `kyc_status`.
- Until then, modules keep their placeholders. Switching is a small change per module: implement the module's placeholder by calling the shared interface, or replace it outright.

## Alternatives considered

| Option | Why not |
|---|---|
| **Keep a placeholder per module** | The same code exists three times, and the real login has to be connected to each copy. |
| **Put `RequireUserId()` that throws in Contracts** | Each module has its own error type and 401 mapping (e.g. `MortgageUnauthenticatedException`). A shared exception would force one error style on everyone. |
| **Return the whole KYC status (enum) instead of `bool`** | Other modules only need "allowed or not" for the 422 rule. A richer type can be added later without breaking this one. |

## Consequences

- Good:
  - One contract for the whole system. When Identity lands, every module gets real authentication and the KYC 422 rule from the same place.
  - No change to existing code in this PR, so nothing can break.
- Bad / costs:
  - The placeholders stay until each module switches to the shared interfaces.
- Follow-ups:
  - Identity module: implement both interfaces and register them in `AddIdentityModule()`.
  - Mortgages (ADR-M017), Leasing and Vaults: switch to these interfaces once the implementation is merged.
