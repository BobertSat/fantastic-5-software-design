using EuroGlobe.Accounts.Services;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Mortgages.Application;
using Microsoft.AspNetCore.Mvc;
using ICurrentUser = EuroGlobe.Mortgages.Application.ICurrentUser;

namespace EuroGlobe.Api.Controllers.Accounts;

public sealed record OpenAccountRequest(string Currency);

[ApiController]
[Route("api/accounts")]
public sealed class AccountsController(ICurrentUser currentUser, AccountManagementService management, IAccountService accounts) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<AccountSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Open(OpenAccountRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized();
        }

        var account = await management.CreateAsync(userId, request.Currency, cancellationToken: cancellationToken);
        return StatusCode(StatusCodes.Status201Created, account.ToSummary());
    }

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AccountSummary>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
        => currentUser.UserId is { } userId
            ? Ok(await accounts.GetAccountsAsync(userId, cancellationToken))
            : Unauthorized();
}
