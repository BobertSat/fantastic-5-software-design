namespace EuroGlobe.Contracts.Events;

/// <summary>
/// Published by the Identity module when a user finishes onboarding: KYC checks passed and 2FA confirmed (SCR-02,
/// ADR-S004). Table 8.1 says this step "initializes primary Account", so Accounts can subscribe to open it.
/// </summary>
public sealed record UserVerified(Guid UserId, string Email, DateTimeOffset VerifiedAt);
