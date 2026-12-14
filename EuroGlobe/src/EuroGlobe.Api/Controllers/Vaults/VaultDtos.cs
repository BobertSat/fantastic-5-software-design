using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Application.Withdrawals;
using EuroGlobe.Vaults.Domain.Withdrawals;

namespace EuroGlobe.Api.Controllers.Vaults;

// Members by user id (§9.3) and/or by e-mail (SCR-16, ADR-S008).
public sealed record CreateVaultBody(string? Name, string? Currency, IReadOnlyList<Guid>? Members, int? Threshold, IReadOnlyList<string>? MemberEmails = null)
{
    public CreateVaultRequest ToRequest() => new(Name, Currency, Members, Threshold, MemberEmails);
}

// Either the user's id or, as on SCR-16, their e-mail.
public sealed record InviteBody(Guid? UserId, string? Email = null);

public sealed record CreateWithdrawalBody(decimal? Amount, string? ToIban, string? Reason, string? TotpCode)
{
    public CreateWithdrawalRequest ToRequest() => new(Amount, ToIban, Reason, TotpCode);
}

public sealed record DecisionBody(WithdrawalDecision? Decision, string? TotpCode);
