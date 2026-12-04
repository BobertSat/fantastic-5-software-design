using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Scoring;

/// <summary>The scoring result: the SCR-07 report and whether the application is approved.</summary>
internal sealed record ScoringOutcome(ScoringReport Report, IReadOnlyList<string> RejectionReasons)
{
    public bool Approved => RejectionReasons.Count == 0;

    /// <summary>Copies the report and the headline numbers onto the mortgage.</summary>
    public void ApplyTo(Mortgage mortgage)
    {
        mortgage.ScoringReport = Report;
        mortgage.CreditScore = (int)Value(CreditBureauRule.Name);
        mortgage.DtiRatio = Value(DtiRule.Name);
        mortgage.LtvRatio = Value(LtvRule.Name);
        mortgage.StressDtiRatio = Value(StressTestRule.Name);
    }

    private decimal Value(string rule) => Report.Rules.Single(r => r.Name == rule).Value;
}

/// <summary>
/// Runs every <see cref="IScoringRule"/> (spec Fig. 1 "Evaluate financial information", SCR-07). The application
/// is approved when every non-informational rule passes (ADR-M005, ADR-M006).
/// </summary>
internal sealed class MortgageScorer(IEnumerable<IScoringRule> rules, InterestStrategyFactory strategies, IOptions<MortgageOptions> options)
{
    public async Task<ScoringOutcome> ScoreAsync(Guid userId, MortgageApplicationData application, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(application.Amount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(application.PropertyValue);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(application.NetMonthlyIncome);

        // The customer chooses the rate only after approval (SCR-08), so DTI uses the worse of the two (ADR-M005).
        var offered = await strategies.CreateAllAsync(cancellationToken);
        var higherInstallment = offered.Max(s => s.CalculateMonthlyPayment(application.Amount, application.TermMonths));
        var stressRate = offered.Max(s => s.GetAnnualRate()) + options.Value.StressTestBps / 10_000m;
        var stressInstallment = AmortizationCalculator.MonthlyPayment(application.Amount, stressRate, application.TermMonths);

        var input = new ScoringInput(userId, application.PropertyValue, application.Amount, application.NetMonthlyIncome,
            application.ExistingMonthlyDebt, higherInstallment, stressInstallment);

        var report = new ScoringReport();
        var reasons = new List<string>();
        foreach (var rule in rules)
        {
            var evaluation = await rule.EvaluateAsync(input, cancellationToken);
            report.Rules.Add(evaluation.Result);
            if (!evaluation.Result.Passed && !evaluation.Result.Informational && evaluation.FailureReason is not null)
            {
                reasons.Add(evaluation.FailureReason);
            }
        }

        return new ScoringOutcome(report, reasons);
    }
}
