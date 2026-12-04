using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Repositories;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Mortgages.Application;
using Microsoft.AspNetCore.Mvc;
using ICurrentUser = EuroGlobe.Mortgages.Application.ICurrentUser;

namespace EuroGlobe.Api.Controllers.Accounts;

public sealed record OpenAccountRequest(string Currency);

[ApiController]
[Route("api/accounts")]
public sealed class AccountsController(ICurrentUser currentUser, AccountManagementService management, IAccountService accounts,
    ITransactionRepository ledger) : ControllerBase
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

    [HttpGet("balance")]
    [ProducesResponseType<IReadOnlyList<CurrencyBalance>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Balance(CancellationToken cancellationToken)
        => currentUser.UserId is { } userId
            ? Ok(await management.GetBalancesByCurrencyAsync(userId, cancellationToken))
            : Unauthorized();

    [HttpGet("{id:guid}")]
    [ProducesResponseType<AccountSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var (account, error) = await FindOwnAsync(id, cancellationToken);
        return error ?? Ok(account!.ToSummary());
    }

    [HttpGet("{id:guid}/transactions")]
    [ProducesResponseType<IReadOnlyList<Transaction>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Transactions(Guid id, [FromQuery] int skip = 0, [FromQuery] int take = 50,
        CancellationToken cancellationToken = default)
    {
        var (account, error) = await FindOwnAsync(id, cancellationToken);
        return error ?? Ok(await ledger.ListByAccountAsync(account!.Id, Math.Clamp(take, 1, 100), Math.Max(skip, 0), cancellationToken));
    }

    private async Task<(IndividualAccount? Account, IActionResult? Error)> FindOwnAsync(Guid id, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return (null, Unauthorized());
        }

        var account = await management.GetAsync(id, cancellationToken);
        if (account is null)
        {
            return (null, NotFound());
        }

        return account.OwnerId == userId ? (account, null) : (null, StatusCode(StatusCodes.Status403Forbidden));
    }
}
