using EuroGlobe.Accounts.Services;
using EuroGlobe.Api.Controllers.Demo;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Accounts;

public sealed record DemoDepositRequest(decimal Amount);

// Demo tool (ADR-J006): puts money into an account, since there is no other way in yet.
[ApiController]
[DemoAdminEndpoint]
[Route("api/admin/accounts")]
public sealed class AdminAccountsController(IAccountService accounts, AccountManagementService management) : ControllerBase
{
    [HttpPost("{id:guid}/deposit")]
    [ProducesResponseType<AccountSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deposit(Guid id, DemoDepositRequest request, CancellationToken cancellationToken)
    {
        if (await management.GetAsync(id, cancellationToken) is null)
        {
            return NotFound();
        }

        await accounts.CreditAsync(id, request.Amount, "Demo deposit", cancellationToken);
        return Ok((await management.GetAsync(id, cancellationToken))!.ToSummary());
    }
}
