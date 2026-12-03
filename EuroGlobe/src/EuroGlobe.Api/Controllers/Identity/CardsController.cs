using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Cards;
using EuroGlobe.Identity.Domain;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Identity;

/// <summary>Card issuance and management (spec §9.2, SCR-21; ADR-S006). Thin: the module does the work.</summary>
[Route("api/cards")]
public sealed class CardsController(ICurrentUser currentUser, ICardManagementService cards) : IdentityControllerBase
{
    /// <summary>
    /// Issues a virtual or physical card on the caller's own active account. The full card number is in this
    /// response only. KYC must be Verified (422 <c>KYC_NOT_VERIFIED</c>).
    /// </summary>
    [HttpPost]
    [ProducesResponseType<IssuedCard>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Issue(IssueCardRequest request, CancellationToken cancellationToken)
    {
        var issued = await cards.IssueAsync(RequireUser(), request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = issued.Card.Id }, issued);
    }

    /// <summary>The caller's cards, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<CardView>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<IReadOnlyList<CardView>> List(CancellationToken cancellationToken) => cards.ListAsync(RequireUser(), cancellationToken);

    [HttpGet("{id:guid}")]
    [ProducesResponseType<CardView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<CardView> Get(Guid id, CancellationToken cancellationToken) => cards.GetAsync(RequireUser(), id, cancellationToken);

    /// <summary>SCR-21 "Freeze Card (Instant Lock)". 409 <c>INVALID_CARD_STATE</c> if not active.</summary>
    [HttpPost("{id:guid}/freeze")]
    [ProducesResponseType<CardView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<CardView> Freeze(Guid id, CancellationToken cancellationToken) => cards.FreezeAsync(RequireUser(), id, cancellationToken);

    [HttpPost("{id:guid}/unfreeze")]
    [ProducesResponseType<CardView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<CardView> Unfreeze(Guid id, CancellationToken cancellationToken) => cards.UnfreezeAsync(RequireUser(), id, cancellationToken);

    /// <summary>Permanent.</summary>
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType<CardView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<CardView> Cancel(Guid id, CancellationToken cancellationToken) => cards.CancelAsync(RequireUser(), id, cancellationToken);

    /// <summary>Raising the limit needs <c>totpCode</c> (422 <c>SCA_FAILED</c>); lowering doesn't.</summary>
    [HttpPut("{id:guid}/limit")]
    [ProducesResponseType<CardView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public Task<CardView> ChangeLimit(Guid id, ChangeCardLimitRequest request, CancellationToken cancellationToken) =>
        cards.ChangeLimitAsync(RequireUser(), id, request, cancellationToken);

    /// <summary>SCR-21 "Change Card PIN via SCA": needs <c>totpCode</c>. Physical cards only.</summary>
    [HttpPost("{id:guid}/pin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ChangePin(Guid id, ChangeCardPinRequest request, CancellationToken cancellationToken)
    {
        await cards.ChangePinAsync(RequireUser(), id, request, cancellationToken);
        return NoContent();
    }

    private Guid RequireUser() => currentUser.UserId ?? throw new IdentityUnauthenticatedException();
}
