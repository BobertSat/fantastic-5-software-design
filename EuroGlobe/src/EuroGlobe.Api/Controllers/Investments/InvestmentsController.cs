using System.Text;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.Application;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Investments;

public sealed record AllocationBody(string Asset, decimal Percent);

public sealed record RoundUpSettingsBody(bool Enabled, int Multiplier, IReadOnlyList<AllocationBody>? Allocations);

public sealed record BuyBody(string? Asset, decimal AmountEur, string? TotpCode, Guid? AccountId);

public sealed record SellBody(string? Asset, decimal? Units, bool All, string? TotpCode, Guid? AccountId);

// SCR-23/24: investment overview, history, buying, selling, assets and round-up settings (ADR-I007 to ADR-I010). The spec defines no investment endpoints.
[ApiController]
[InvestmentProblemDetails]
[Route("api/investments")]
public sealed class InvestmentsController(ICurrentUser currentUser, IInvestmentService investments) : ControllerBase
{
    public const int DefaultTake = 50;
    public const int DefaultDays = 30;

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

    // SCR-23 history chart: one point per day from the daily snapshot job (ADR-I009).
    [HttpGet("performance")]
    [ProducesResponseType<PerformanceView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Performance([FromQuery] int days = DefaultDays, CancellationToken cancellationToken = default) =>
        currentUser.UserId is { } userId
            ? Ok(await investments.GetPerformanceAsync(userId, days, cancellationToken))
            : Unauthorized();

    // SCR-23 "Invest": buy now for a EUR amount, confirmed with a 2FA code (ADR-I008).
    [HttpPost("orders")]
    [ProducesResponseType<OrderView>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Buy(BuyBody body, [FromServices] IManualBuyService buyer, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized();
        }

        var order = await buyer.BuyAsync(userId, new BuyRequest(body.Asset ?? "", body.AmountEur, body.TotpCode, body.AccountId), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, order);
    }

    // Sell units (or all) at the current price; the EUR goes to the user's EUR account. Confirmed with a 2FA code (ADR-I010).
    [HttpPost("sales")]
    [ProducesResponseType<OrderView>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Sell(SellBody body, [FromServices] IManualSellService seller, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized();
        }

        var order = await seller.SellAsync(userId, new SellRequest(body.Asset ?? "", body.Units, body.All, body.TotpCode, body.AccountId), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, order);
    }

    // Every card payment's round-up and what happened to it (invested, skipped and why, failed).
    [HttpGet("round-ups")]
    [ProducesResponseType<IReadOnlyList<RoundUpView>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RoundUps([FromQuery] int take = DefaultTake, CancellationToken cancellationToken = default) =>
        currentUser.UserId is { } userId
            ? Ok(await investments.GetRoundUpsAsync(userId, take, cancellationToken))
            : Unauthorized();

    // SCR-24 "Export Tax CSV Statement": all buys and sales of one year (UTC), or of all time without ?year (ADR-I011).
    [HttpGet("statement")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Statement([FromQuery] int? year, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized();
        }

        var statement = await investments.GetStatementAsync(userId, year, cancellationToken);
        // With the UTF-8 byte order mark, Excel shows the file correctly when it is opened by double-click.
        byte[] bytes = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(statement.Csv)];
        return File(bytes, "text/csv; charset=utf-8", statement.FileName);
    }
}
