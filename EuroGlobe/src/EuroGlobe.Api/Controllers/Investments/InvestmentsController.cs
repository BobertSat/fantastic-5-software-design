using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.Application;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Investments;

public sealed record AllocationBody(string Asset, decimal Percent);

public sealed record RoundUpSettingsBody(bool Enabled, int Multiplier, IReadOnlyList<AllocationBody>? Allocations);

// SCR-23/24: investment overview, assets and round-up settings (ADR-I007). The spec defines no investment endpoints.
[ApiController]
[InvestmentProblemDetails]
[Route("api/investments")]
public sealed class InvestmentsController(ICurrentUser currentUser, IInvestmentService investments) : ControllerBase
{
    public const int DefaultTake = 50;

    // Public market data: no sign-in needed.
    [HttpGet("assets")]
    [ProducesResponseType<IReadOnlyList<AssetView>>(StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<AssetView>> Assets(CancellationToken cancellationToken) =>
        await investments.GetAssetsAsync(cancellationToken);

    [HttpGet("round-up-settings")]
    [ProducesResponseType<RoundUpSettingsView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetRoundUpSettings(CancellationToken cancellationToken) =>
        currentUser.UserId is { } userId
            ? Ok(await investments.GetRoundUpSettingsAsync(userId, cancellationToken))
            : Unauthorized();

    [HttpPut("round-up-settings")]
    [ProducesResponseType<RoundUpSettingsView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> PutRoundUpSettings(RoundUpSettingsBody body, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized();
        }

        var allocations = (body.Allocations ?? []).Select(a => new AllocationView(a?.Asset ?? "", a?.Percent ?? 0m)).ToList();
        return Ok(await investments.UpdateRoundUpSettingsAsync(userId,
            new UpdateRoundUpSettings(body.Enabled, body.Multiplier, allocations), cancellationToken));
    }

    [HttpGet("portfolio")]
    [ProducesResponseType<PortfolioView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Portfolio(CancellationToken cancellationToken) =>
        currentUser.UserId is { } userId
            ? Ok(await investments.GetPortfolioAsync(userId, cancellationToken))
            : Unauthorized();

    [HttpGet("orders")]
    [ProducesResponseType<IReadOnlyList<OrderView>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Orders([FromQuery] int take = DefaultTake, CancellationToken cancellationToken = default) =>
        currentUser.UserId is { } userId
            ? Ok(await investments.GetOrdersAsync(userId, take, cancellationToken))
            : Unauthorized();

    // Every card payment's round-up and what happened to it (invested, skipped and why, failed).
    [HttpGet("round-ups")]
    [ProducesResponseType<IReadOnlyList<RoundUpView>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RoundUps([FromQuery] int take = DefaultTake, CancellationToken cancellationToken = default) =>
        currentUser.UserId is { } userId
            ? Ok(await investments.GetRoundUpsAsync(userId, take, cancellationToken))
            : Unauthorized();
}
