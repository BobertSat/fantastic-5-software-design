using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Euribor;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Application;

/// <summary>Story 1 / SCR-08: compare the fixed and variable options before applying.</summary>
public interface IMortgageQuoteService
{
    /// <exception cref="MortgageValidationException">Amount or term outside the configured limits.</exception>
    Task<MortgageQuote> QuoteAsync(QuoteRequest request, CancellationToken cancellationToken);
}

public sealed class QuoteRequest
{
    /// <summary>The loan, EUR.</summary>
    /// <example>200000</example>
    public decimal Amount { get; init; }

    /// <summary>Repayment term in months.</summary>
    /// <example>300</example>
    public int TermMonths { get; init; }
}

public sealed class MortgageQuote
{
    public required decimal Amount { get; init; }

    public required int TermMonths { get; init; }

    public required IReadOnlyList<RateOptionQuote> Options { get; init; }
}

public sealed class RateOptionQuote
{
    public required RateType RateType { get; init; }

    public required decimal AnnualRate { get; init; }

    /// <summary>Only for <see cref="RateType.Variable"/>: the Euribor and margin the rate is built from.</summary>
    public decimal? Euribor { get; init; }

    public decimal? Margin { get; init; }

    public required decimal MonthlyPayment { get; init; }

    public required decimal TotalInterest { get; init; }

    /// <summary>Everything repaid: amount + total interest.</summary>
    public required decimal TotalCost { get; init; }
}

/// <summary>Builds the pricing strategies from configuration and the current Euribor.</summary>
internal sealed class InterestStrategyFactory(IOptions<MortgageOptions> options, ICentralBankAdapter centralBank)
{
    public async Task<IReadOnlyList<IInterestCalculationStrategy>> CreateAllAsync(CancellationToken cancellationToken) =>
    [
        await CreateAsync(RateType.Fixed, cancellationToken),
        await CreateAsync(RateType.Variable, cancellationToken),
    ];

    public async Task<IInterestCalculationStrategy> CreateAsync(RateType type, CancellationToken cancellationToken) => type switch
    {
        RateType.Fixed => new FixedRateStrategy(options.Value.FixedAnnualRate),
        RateType.Variable => new VariableRateStrategy(await centralBank.GetCurrentEuriborAsync(cancellationToken), options.Value.VariableMargin),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown rate type."),
    };
}

internal sealed class MortgageQuoteService(InterestStrategyFactory strategies, IOptions<MortgageOptions> options) : IMortgageQuoteService
{
    public async Task<MortgageQuote> QuoteAsync(QuoteRequest request, CancellationToken cancellationToken)
    {
        Validate(request, options.Value);

        var quotes = new List<RateOptionQuote>();
        foreach (var strategy in await strategies.CreateAllAsync(cancellationToken))
        {
            var totalInterest = strategy.CalculateInterest(request.Amount, request.TermMonths);
            var variable = strategy as VariableRateStrategy;
            quotes.Add(new RateOptionQuote
            {
                RateType = strategy.Type,
                AnnualRate = strategy.GetAnnualRate(),
                Euribor = variable?.Euribor,
                Margin = variable?.Margin,
                MonthlyPayment = strategy.CalculateMonthlyPayment(request.Amount, request.TermMonths),
                TotalInterest = totalInterest,
                TotalCost = request.Amount + totalInterest,
            });
        }

        return new MortgageQuote { Amount = request.Amount, TermMonths = request.TermMonths, Options = quotes };
    }

    private static void Validate(QuoteRequest request, MortgageOptions limits)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.Amount < limits.MinAmount || request.Amount > limits.MaxAmount)
        {
            errors["amount"] = [FormattableString.Invariant($"Must be between {limits.MinAmount:0.##} and {limits.MaxAmount:0.##}.")];
        }
        else if (request.Amount != AmortizationCalculator.RoundMoney(request.Amount))
        {
            errors["amount"] = ["Must have at most 2 decimal places."];
        }

        if (request.TermMonths < limits.MinTermMonths || request.TermMonths > limits.MaxTermMonths)
        {
            errors["termMonths"] = [$"Must be between {limits.MinTermMonths} and {limits.MaxTermMonths} months."];
        }

        if (errors.Count > 0)
        {
            throw new MortgageValidationException(errors);
        }
    }
}
