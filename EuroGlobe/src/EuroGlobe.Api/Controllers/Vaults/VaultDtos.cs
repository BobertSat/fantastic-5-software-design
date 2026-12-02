using EuroGlobe.Vaults.Application;

namespace EuroGlobe.Api.Controllers.Vaults;

public sealed record CreateVaultBody(string? Name, string? Currency, IReadOnlyList<Guid>? Members, int? Threshold)
{
    public CreateVaultRequest ToRequest() => new(Name, Currency, Members, Threshold);
}

public sealed record InviteBody(Guid? UserId);

public sealed record DemoDepositBody(decimal? Amount);
