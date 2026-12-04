using EuroGlobe.Vaults.Application.Withdrawals;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Vaults;

[Route("api/vaults/{vaultId:guid}/withdrawals")]
public sealed class WithdrawalsController(IWithdrawalService withdrawals) : VaultControllerBase
{
    [HttpPost]
    [ProducesResponseType<WithdrawalCreatedView>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<WithdrawalCreatedView>> Create(Guid vaultId, CreateWithdrawalBody body, CancellationToken cancellationToken)
    {
        var created = await withdrawals.CreateAsync(vaultId, body.ToRequest(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { vaultId, withdrawalId = created.Id }, created);
    }

    [HttpPost("{withdrawalId:guid}/approve")]
    [ProducesResponseType<WithdrawalDecisionView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public Task<WithdrawalDecisionView> Decide(Guid vaultId, Guid withdrawalId, DecisionBody body, CancellationToken cancellationToken) =>
        withdrawals.DecideAsync(vaultId, withdrawalId, body.Decision, body.TotpCode, cancellationToken);

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<WithdrawalView>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IReadOnlyList<WithdrawalView>> List(Guid vaultId, CancellationToken cancellationToken) =>
        withdrawals.ListAsync(vaultId, cancellationToken);

    [HttpGet("{withdrawalId:guid}")]
    [ProducesResponseType<WithdrawalView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<WithdrawalView> Get(Guid vaultId, Guid withdrawalId, CancellationToken cancellationToken) =>
        withdrawals.GetAsync(vaultId, withdrawalId, cancellationToken);
}
