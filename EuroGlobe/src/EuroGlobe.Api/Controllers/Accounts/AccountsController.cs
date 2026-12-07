using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Repositories;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Accounts;

public sealed record OpenAccountRequest(string Currency);

public sealed record TransferRequest(string ToIban, decimal Amount, string Currency, string TotpCode);

public sealed record TransferResult(Guid TransferId, string Status);

[ApiController]
[Route("api/accounts")]
public sealed class AccountsController(ICurrentUser currentUser, AccountManagementService management, IAccountService accounts,
    ITransactionRepository ledger, IKycStatusService kyc) : ControllerBase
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

        await RequireKycAsync(userId, cancellationToken);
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
        [FromQuery] bool newestFirst = false, CancellationToken cancellationToken = default)
    {
        var (account, error) = await FindOwnAsync(id, cancellationToken);
        return error ?? Ok(await ledger.ListByAccountAsync(account!.Id, Math.Clamp(take, 1, 100), Math.Max(skip, 0), newestFirst, cancellationToken));
    }

    // Spec §11.1: without completed KYC, opening accounts and transfers are refused with 422.
    private async Task RequireKycAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!await kyc.IsVerifiedAsync(userId, cancellationToken))
        {
            throw new AccountOperationException(AccountOperationException.KycNotVerified, "Identity verification (KYC) must be completed first.");
        }
    }

    [HttpPost("{id:guid}/transfers")]
    [ProducesResponseType<TransferResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Transfer(Guid id, TransferRequest request, CancellationToken cancellationToken)
    {
        var (account, error) = await FindOwnAsync(id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        await RequireKycAsync(account!.OwnerId, cancellationToken);
        var transferId = await accounts.TransferAsync(account.Id, request.ToIban, request.Amount, request.Currency, request.TotpCode, cancellationToken);
        return Ok(new TransferResult(transferId, "completed"));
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
