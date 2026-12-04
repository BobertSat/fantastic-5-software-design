using System.Globalization;
using EuroGlobe.Mortgages.Domain;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Scoring;

/// <summary>Everything the rules need, computed once per application.</summary>
internal sealed record ScoringInput(
    Guid UserId,
    decimal PropertyValue,
    decimal Amount,
    decimal NetMonthlyIncome,
    decimal ExistingMonthlyDebt,
    decimal HigherInstallment,
    decimal StressInstallment);

/// <summary>One rule's outcome, plus the customer-facing reason when a blocking rule fails.</summary>
internal sealed record RuleEvaluation(ScoringRuleResult Result, string? FailureReason);

/// <summary>One row of the SCR-07 "automated risk scoring engine".</summary>
internal interface IScoringRule
{
    Task<RuleEvaluation> EvaluateAsync(ScoringInput input, CancellationToken cancellationToken);
}

internal static class Ratios
{
    /// <summary>Ratios are compared exactly and stored to 6 decimals (numeric(9,6)).</summary>
    public static decimal Store(decimal ratio) => Math.Round(ratio, 6, MidpointRounding.AwayFromZero);

    public static string Percent(decimal ratio) => (ratio * 100).ToString("0.##", CultureInfo.InvariantCulture) + " %";
}

/// <summary>Credit bureau score at or above <c>CreditBureau:MinScore</c> (ADR-M014).</summary>
internal sealed class CreditBureauRule(ICreditBureauService bureau, IOptions<MortgageOptions> options) : IScoringRule
{
    public const string Name = "CreditBureau";

    public async Task<RuleEvaluation> EvaluateAsync(ScoringInput input, CancellationToken cancellationToken)
    {
        var score = await bureau.GetScoreAsync(input.UserId, cancellationToken);
        var minimum = options.Value.CreditBureau.MinScore;
        var passed = score >= minimum;
        return new RuleEvaluation(
            new ScoringRuleResult { Name = Name, Value = score, Limit = minimum, Passed = passed },
            passed ? null : $"Credit score {score} is below the minimum of {minimum}.");
    }
}

/// <summary>
/// Debt-to-income: (existing monthly debt + the higher of the fixed and variable installments) / net monthly
/// income, at most <c>MaxDti</c> (spec §4.1: 35 %; ADR-M005).
/// </summary>
internal sealed class DtiRule(IOptions<MortgageOptions> options) : IScoringRule
{
    public const string Name = "DTI";

    public Task<RuleEvaluation> EvaluateAsync(ScoringInput input, CancellationToken cancellationToken)
    {
        var ratio = (input.ExistingMonthlyDebt + input.HigherInstallment) / input.NetMonthlyIncome;
        var limit = options.Value.MaxDti;
        var passed = ratio <= limit;
        return Task.FromResult(new RuleEvaluation(
            new ScoringRuleResult { Name = Name, Value = Ratios.Store(ratio), Limit = limit, Passed = passed },
            passed ? null : $"Debt-to-income ratio {Ratios.Percent(ratio)} is above the {Ratios.Percent(limit)} limit."));
    }
}

/// <summary>Loan-to-value: amount / property value, at most <c>MaxLtv</c> (spec §4.1: 85 %, i.e. 15 % down).</summary>
internal sealed class LtvRule(IOptions<MortgageOptions> options) : IScoringRule
{
    public const string Name = "LTV";

    public Task<RuleEvaluation> EvaluateAsync(ScoringInput input, CancellationToken cancellationToken)
    {
        var ratio = input.Amount / input.PropertyValue;
        var limit = options.Value.MaxLtv;
        var passed = ratio <= limit;
        return Task.FromResult(new RuleEvaluation(
            new ScoringRuleResult { Name = Name, Value = Ratios.Store(ratio), Limit = limit, Passed = passed },
            passed ? null : $"Loan-to-value ratio {Ratios.Percent(ratio)} is above the {Ratios.Percent(limit)} limit."));
    }
}

/// <summary>
/// SCR-07 "Stress Test (+200bps)": DTI if the higher rate rose by <c>StressTestBps</c>. Informational only,
/// it never blocks approval (ADR-M005).
/// </summary>
internal sealed class StressTestRule(IOptions<MortgageOptions> options) : IScoringRule
{
    public const string Name = "StressTest";

    public Task<RuleEvaluation> EvaluateAsync(ScoringInput input, CancellationToken cancellationToken)
    {
        var ratio = (input.ExistingMonthlyDebt + input.StressInstallment) / input.NetMonthlyIncome;
        var limit = options.Value.MaxDti;
        return Task.FromResult(new RuleEvaluation(
            new ScoringRuleResult { Name = Name, Value = Ratios.Store(ratio), Limit = limit, Passed = ratio <= limit, Informational = true },
            FailureReason: null));
    }
}
