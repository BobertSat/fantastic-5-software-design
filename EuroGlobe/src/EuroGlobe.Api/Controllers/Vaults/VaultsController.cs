using EuroGlobe.Vaults.Application;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Vaults;

[Route("api/vaults")]
public sealed class VaultsController(IVaultService vaults) : VaultControllerBase
{
    [HttpPost]
    [ProducesResponseType<VaultView>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<VaultView>> Create(CreateVaultBody body, CancellationToken cancellationToken)
    {
        var vault = await vaults.CreateAsync(body.ToRequest(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = vault.Id }, vault);
    }

    [HttpPost("{id:guid}/invitations")]
    [ProducesResponseType<VaultView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public Task<VaultView> Invite(Guid id, InviteBody body, CancellationToken cancellationToken) =>
        body.Email is not null
            ? vaults.InviteByEmailAsync(id, body.Email, cancellationToken)
            : vaults.InviteAsync(id, body.UserId ?? Guid.Empty, cancellationToken);

    [HttpPost("{id:guid}/invitations/accept")]
    [ProducesResponseType<VaultView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<VaultView> Accept(Guid id, CancellationToken cancellationToken) => vaults.AcceptAsync(id, cancellationToken);

    [HttpPost("{id:guid}/invitations/decline")]
    [ProducesResponseType<VaultView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<VaultView> Decline(Guid id, CancellationToken cancellationToken) => vaults.DeclineAsync(id, cancellationToken);

    [HttpPost("{id:guid}/finalize")]
    [ProducesResponseType<VaultView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public Task<VaultView> Finalize(Guid id, CancellationToken cancellationToken) => vaults.FinalizeAsync(id, cancellationToken);

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<VaultView>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<IReadOnlyList<VaultView>> GetMine(CancellationToken cancellationToken) => vaults.GetMyVaultsAsync(cancellationToken);

    [HttpGet("{id:guid}")]
    [ProducesResponseType<VaultView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<VaultView> Get(Guid id, CancellationToken cancellationToken) => vaults.GetAsync(id, cancellationToken);
}
