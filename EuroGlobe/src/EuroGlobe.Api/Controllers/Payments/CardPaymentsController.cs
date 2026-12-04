using EuroGlobe.Api.Controllers.Accounts;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Payments.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace EuroGlobe.Api.Controllers.Payments;

public sealed record CardPaymentRequest(decimal Amount, string Currency, string Merchant);

public sealed record CardPaymentReceipt(Guid TransactionId, string Merchant, decimal Amount, decimal RoundUpAmount, decimal TotalCharged, string Currency);

// SCR-22: a card payment at a shop (the spec has no endpoint for it; ADR-P001). The signed-in user must own the card.
[ApiController]
[Route("api/cards")]
public sealed class CardPaymentsController(ICurrentUser currentUser, ICardPaymentService payments, ProblemDetailsFactory problems) : ControllerBase
{
    [HttpPost("{cardId:guid}/payments")]
    [ProducesResponseType<CardPaymentReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Pay(Guid cardId, CardPaymentRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized();
        }

        var result = await payments.ProcessAsync(cardId, request.Amount, request.Currency, request.Merchant, userId, cancellationToken);
        if (result.Success)
        {
            return Ok(new CardPaymentReceipt(result.TransactionId!.Value, request.Merchant, result.Amount, result.RoundUpAmount,
                result.TotalCharged, result.Currency));
        }

        var status = StatusFor(result.FailureCode!);
        var problem = problems.CreateProblemDetails(HttpContext, status, "Card payment refused", detail: result.FailureReason);
        problem.Extensions["code"] = result.FailureCode;
        return new ObjectResult(problem) { StatusCode = status };
    }

    public static int StatusFor(string code) => code switch
    {
        "INVALID_AMOUNT" => StatusCodes.Status400BadRequest,
        CardPaymentResult.CardNotYours => StatusCodes.Status403Forbidden,
        "CARD_NOT_FOUND" => StatusCodes.Status404NotFound,
        "CARD_FROZEN" or "CARD_CANCELLED" or "CARD_EXPIRED" => StatusCodes.Status409Conflict,
        "DAILY_LIMIT_EXCEEDED" or "CARD_PAYMENT_DECLINED" or CardPaymentResult.PaymentFailed => StatusCodes.Status422UnprocessableEntity,
        _ => AccountProblemDetailsFilter.StatusFor(code),
    };
}
