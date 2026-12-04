using EuroGlobe.Api.Controllers.Demo;
using EuroGlobe.Vaults.Application;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Vaults;

// Development-only demo tool (ADR-J006): funds a vault while the temporary gateway can't receive transfers (ADR-V002).
[DemoAdminEndpoint]
[Route("api/admin/vaults")]
public sealed class VaultDemoController(IVaultDemoService demo) : VaultControllerBase
{
    [HttpPost("{id:guid}/deposit")]
    [ProducesResponseType<DemoDepositView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<DemoDepositView> Deposit(Guid id, DemoDepositBody body, CancellationToken cancellationToken) =>
        demo.DepositAsync(id, body.Amount ?? 0m, cancellationToken);
}
