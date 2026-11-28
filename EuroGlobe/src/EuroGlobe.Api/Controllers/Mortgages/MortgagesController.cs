using EuroGlobe.Mortgages.Application;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Mortgages;

/// <summary>Smart Mortgage endpoints (spec §9.2, SCR-06 to SCR-10). Thin: the module does the work.</summary>
[Route("api/mortgages")]
public sealed class MortgagesController(ICurrentUser currentUser) : MortgageControllerBase
{
    /// <summary>
    /// Story 1 / SCR-08: monthly payment, total interest and total cost for the fixed and the variable rate.
    /// Nothing is stored.
    /// </summary>
    [HttpPost("quote")]
    [ProducesResponseType<MortgageQuote>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<MortgageQuote> Quote(QuoteRequest request, [FromServices] IMortgageQuoteService quotes, CancellationToken cancellationToken)
    {
        currentUser.RequireUserId();
        return await quotes.QuoteAsync(request, cancellationToken);
    }
}
