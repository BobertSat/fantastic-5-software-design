using EuroGlobe.Contracts.Interfaces;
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
    [ProblemResponse(StatusCodes.Status400BadRequest)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    public async Task<MortgageQuote> Quote(QuoteRequest request, [FromServices] IMortgageQuoteService quotes, CancellationToken cancellationToken)
    {
        currentUser.RequireUserId();
        return await quotes.QuoteAsync(request, cancellationToken);
    }

    /// <summary>
    /// SCR-06 → SCR-07: apply. The application is scored immediately and comes back Approved or Rejected,
    /// with the scoring report (ADR-M006).
    /// </summary>
    [HttpPost]
    [ProducesResponseType<MortgageDetails>(StatusCodes.Status201Created)]
    [ProblemResponse(StatusCodes.Status400BadRequest)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Apply(ApplyForMortgageRequest request, [FromServices] IMortgageService mortgages, CancellationToken cancellationToken)
    {
        var mortgage = await mortgages.ApplyAsync(currentUser.RequireUserId(), request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = mortgage.Id }, mortgage);
    }

    /// <summary>The signed-in customer's mortgages, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<MortgageListItem>>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    public Task<IReadOnlyList<MortgageListItem>> List([FromServices] IMortgageService mortgages, CancellationToken cancellationToken) =>
        mortgages.ListAsync(currentUser.RequireUserId(), cancellationToken);

    /// <summary>One mortgage: state, terms and balances (SCR-07 to SCR-10).</summary>
    /// <param name="id">The mortgage id.</param>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<MortgageDetails>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    public Task<MortgageDetails> Get(Guid id, [FromServices] IMortgageService mortgages, CancellationToken cancellationToken) =>
        mortgages.GetAsync(currentUser.RequireUserId(), id, cancellationToken);

    /// <summary>SCR-07: the automated risk scoring.</summary>
    /// <param name="id">The mortgage id.</param>
    [HttpGet("{id:guid}/scoring")]
    [ProducesResponseType<ScoringResult>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    public Task<ScoringResult> Scoring(Guid id, [FromServices] IMortgageService mortgages, CancellationToken cancellationToken) =>
        mortgages.GetScoringAsync(currentUser.RequireUserId(), id, cancellationToken);

    /// <summary>Every state change with who made it and why (audit trail, ADR-M006).</summary>
    /// <param name="id">The mortgage id.</param>
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType<IReadOnlyList<StateTransitionView>>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    public Task<IReadOnlyList<StateTransitionView>> History(Guid id, [FromServices] IMortgageService mortgages, CancellationToken cancellationToken) =>
        mortgages.GetHistoryAsync(currentUser.RequireUserId(), id, cancellationToken);

    /// <summary>SCR-08: choose fixed or variable (Approved only; choosing again replaces it).</summary>
    /// <param name="id">The mortgage id.</param>
    [HttpPost("{id:guid}/rate-decision")]
    [ProducesResponseType<RateDecisionResult>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status400BadRequest)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    [ProblemResponse(StatusCodes.Status409Conflict)]
    public Task<RateDecisionResult> DecideRate(Guid id, RateDecisionRequest request, [FromServices] IMortgageContractService contracts, CancellationToken cancellationToken) =>
        contracts.DecideRateAsync(currentUser.RequireUserId(), id, request, cancellationToken);

    /// <summary>
    /// SCR-09: sign with the authenticator code. The mortgage becomes Active, the schedule is created and the loan is
    /// paid into the chosen account (ADR-M013, ADR-M016).
    /// </summary>
    /// <param name="id">The mortgage id.</param>
    [HttpPost("{id:guid}/sign")]
    [ProducesResponseType<MortgageDetails>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status400BadRequest)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    [ProblemResponse(StatusCodes.Status409Conflict)]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity)]
    public Task<MortgageDetails> Sign(Guid id, SignContractRequest request, [FromServices] IMortgageContractService contracts, CancellationToken cancellationToken) =>
        contracts.SignAsync(currentUser.RequireUserId(), id, request, cancellationToken);

    /// <summary>SCR-10: the amortization schedule (empty until signed).</summary>
    /// <param name="id">The mortgage id.</param>
    [HttpGet("{id:guid}/schedule")]
    [ProducesResponseType<IReadOnlyList<InstallmentView>>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    public Task<IReadOnlyList<InstallmentView>> Schedule(Guid id, [FromServices] IMortgageContractService contracts, CancellationToken cancellationToken) =>
        contracts.GetScheduleAsync(currentUser.RequireUserId(), id, cancellationToken);

    /// <summary>
    /// Pays every installment due so far in one go, with no authenticator code (ADR-M009, ADR-M013). A Delinquent
    /// mortgage with nothing overdue afterwards is Active again.
    /// </summary>
    /// <param name="id">The mortgage id.</param>
    [HttpPost("{id:guid}/payments")]
    [ProducesResponseType<PaymentResult>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    [ProblemResponse(StatusCodes.Status409Conflict)]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity)]
    public Task<PaymentResult> PayDue(Guid id, [FromServices] IMortgageRepaymentService repayments, CancellationToken cancellationToken) =>
        repayments.PayDueAsync(currentUser.RequireUserId(), id, cancellationToken);

    /// <summary>SCR-10: what repaying <paramref name="amount"/> early would do, in both modes. Nothing is changed.</summary>
    /// <param name="id">The mortgage id.</param>
    /// <param name="amount">EUR to repay, more than 0 and at most the remaining principal, e.g. 10000.</param>
    [HttpGet("{id:guid}/amortize/preview")]
    [ProducesResponseType<EarlyRepaymentPreview>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status400BadRequest)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    [ProblemResponse(StatusCodes.Status409Conflict)]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity)]
    public Task<EarlyRepaymentPreview> PreviewEarlyRepayment(Guid id, [FromQuery] decimal? amount, [FromServices] IMortgageEarlyRepaymentService earlyRepayments,
        CancellationToken cancellationToken) =>
        earlyRepayments.PreviewAsync(currentUser.RequireUserId(), id, amount, cancellationToken);

    /// <summary>
    /// SCR-10: repay early with the authenticator code, reducing the term or the installment (ADR-M021, ADR-M013).
    /// Active only; repaying everything closes the mortgage.
    /// </summary>
    /// <param name="id">The mortgage id.</param>
    [HttpPost("{id:guid}/amortize")]
    [ProducesResponseType<EarlyRepaymentResult>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status400BadRequest)]
    [ProblemResponse(StatusCodes.Status401Unauthorized)]
    [ProblemResponse(StatusCodes.Status403Forbidden)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    [ProblemResponse(StatusCodes.Status409Conflict)]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity)]
    public Task<EarlyRepaymentResult> RepayEarly(Guid id, EarlyRepaymentRequest request, [FromServices] IMortgageEarlyRepaymentService earlyRepayments,
        CancellationToken cancellationToken) =>
        earlyRepayments.RepayAsync(currentUser.RequireUserId(), id, request, cancellationToken);
}
