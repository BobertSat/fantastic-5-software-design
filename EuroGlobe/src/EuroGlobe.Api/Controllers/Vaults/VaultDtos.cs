using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Application.Withdrawals;
using EuroGlobe.Vaults.Domain.Withdrawals;

namespace EuroGlobe.Api.Controllers.Vaults;

public sealed record CreateVaultBody(string? Name, string? Currency, IReadOnlyList<Guid>? Members, int? Threshold)
{
    public CreateVaultRequest ToRequest() => new(Name, Currency, Members, Threshold);
}

public sealed record InviteBody(Guid? UserId);

public sealed record DemoDepositBody(decimal? Amount);

public sealed record CreateWithdrawalBody(decimal? Amount, string? ToIban, string? Reason, string? TotpCode)
{
    public CreateWithdrawalRequest ToRequest() => new(Amount, ToIban, Reason, TotpCode);
}

public sealed record DecisionBody(WithdrawalDecision? Decision, string? TotpCode);
