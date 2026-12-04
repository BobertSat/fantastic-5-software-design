using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Euribor;
using EuroGlobe.Mortgages.Scoring;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Tests.Scoring;

/// <summary>Expected ratios and installments were computed independently in Python's decimal.</summary>
public sealed class ScoringTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private sealed class FixedEuribor(decimal rate) : ICentralBankAdapter
    {
        public Task<decimal> GetCurrentEuriborAsync(CancellationToken cancellationToken) => Task.FromResult(rate);
    }

    private static MortgageScorer Scorer(MortgageOptions? configured = null)
    {
        var options = Options.Create(configured ?? new MortgageOptions());
        IScoringRule[] rules =
        [
            new CreditBureauRule(new MockCreditBureauService(options), options),
            new DtiRule(options),
            new LtvRule(options),
            new StressTestRule(options),
        ];
        return new MortgageScorer(rules, new InterestStrategyFactory(options, new FixedEuribor(0.0275m)), options);
    }

    private static MortgageApplicationData Application(decimal property = 250_000m, decimal amount = 200_000m, decimal income = 4_800m, decimal debt = 250m) =>
        new(Guid.NewGuid(), property, property - amount, amount, 300, MortgagePurpose.Primary, income, debt, "doc-1", true);

    private static ScoringRuleResult Rule(ScoringOutcome outcome, string name) => outcome.Report.Rules.Single(r => r.Name == name);

    // --- Credit bureau mock (ADR-M014) ---

    [Theory]
    [InlineData("11111111-1111-1111-1111-111111111111", 624)]
    [InlineData("22222222-2222-2222-2222-222222222222", 780)]
    [InlineData("01234567-89ab-cdef-0123-456789abcdef", 633)]
    public async Task MockCreditBureau_KnownUser_GetsStableScore(string user, int expected)
    {
        var bureau = new MockCreditBureauService(Options.Create(new MortgageOptions()));

        Assert.Equal(expected, await bureau.GetScoreAsync(Guid.Parse(user), Ct));
        Assert.Equal(expected, await bureau.GetScoreAsync(Guid.Parse(user), Ct));
    }

    [Fact]
    public async Task MockCreditBureau_AnyUser_ScoresWithin620To850()
    {
        var bureau = new MockCreditBureauService(Options.Create(new MortgageOptions()));

        for (var i = 0; i < 2_000; i++)
        {
            Assert.InRange(await bureau.GetScoreAsync(Guid.NewGuid(), Ct), 620, 850);
        }
    }

    [Fact]
    public async Task MockCreditBureau_BlockedUser_Gets450()
    {
        var options = new MortgageOptions();
        options.CreditBureau.BlockedUserIds.Add(UserB);

        Assert.Equal(450, await new MockCreditBureauService(Options.Create(options)).GetScoreAsync(UserB, Ct));
    }

    // --- The whole scoring (SCR-07) ---

    [Fact]
    public async Task ScoreAsync_TypicalApplication_IsApprovedWithFullReportInScr07Order()
    {
        var outcome = await Scorer().ScoreAsync(UserA, Application(), Ct);

        Assert.True(outcome.Approved);
        Assert.Empty(outcome.RejectionReasons);
        Assert.Equal(["CreditBureau", "DTI", "LTV", "StressTest"], outcome.Report.Rules.Select(r => r.Name));
        Assert.Equal((624m, 600m, true), (Rule(outcome, "CreditBureau").Value, Rule(outcome, "CreditBureau").Limit, Rule(outcome, "CreditBureau").Passed));
        Assert.Equal((0.275481m, 0.35m), (Rule(outcome, "DTI").Value, Rule(outcome, "DTI").Limit));   // (250 + 1,072.31) / 4,800
        Assert.Equal((0.8m, 0.85m), (Rule(outcome, "LTV").Value, Rule(outcome, "LTV").Limit));
        Assert.Equal(0.324375m, Rule(outcome, "StressTest").Value);                                   // (250 + 1,307.00) / 4,800 at 6.15 %
        Assert.True(Rule(outcome, "StressTest").Informational);
        Assert.All(outcome.Report.Rules.Where(r => r.Name != "StressTest"), r => Assert.False(r.Informational));
    }

    [Theory]
    [InlineData(4_000, true)]   // (327.69 + 1,072.31) / 4,000 = exactly 35 %
    [InlineData(3_999, false)]  // 35.009 %
    public async Task ScoreAsync_DtiAtExactly35Percent_PassesAndAboveFails(int income, bool approved)
    {
        var outcome = await Scorer().ScoreAsync(UserA, Application(income: income, debt: 327.69m), Ct);

        Assert.Equal(approved, outcome.Approved);
        Assert.Equal(approved, Rule(outcome, "DTI").Passed);
        if (!approved)
        {
            Assert.Contains("Debt-to-income ratio 35.01 % is above the 35 % limit.", outcome.RejectionReasons);
        }
    }

    [Theory]
    [InlineData(200_000, true)]       // 200,000 / 250,000 = 80 %
    [InlineData(212_500, true)]       // 212,500 / 250,000 = exactly 85 %
    [InlineData(212_500.01, false)]   // just above
    public async Task ScoreAsync_LtvAtExactly85Percent_PassesAndAboveFails(double amount, bool approved)
    {
        // A high income keeps DTI out of the way.
        var outcome = await Scorer().ScoreAsync(UserA, Application(amount: (decimal)amount, income: 50_000m), Ct);

        Assert.Equal(approved, Rule(outcome, "LTV").Passed);
        Assert.Equal(approved, outcome.Approved);
    }

    [Fact]
    public async Task ScoreAsync_FixedRateIsHigher_DtiUsesTheFixedInstallment()
    {
        var outcome = await Scorer(new MortgageOptions { FixedAnnualRate = 0.05m }).ScoreAsync(UserA, Application(), Ct);

        Assert.Equal(0.295663m, Rule(outcome, "DTI").Value); // (250 + 1,169.18 at 5 %) / 4,800
    }

    [Fact]
    public async Task ScoreAsync_StressTestFails_IsStillApproved()
    {
        // DTI (250 + 1,072.31) / 3,800 = 34.8 % passes; at +200 bps (250 + 1,307) / 3,800 = 41 % fails.
        var outcome = await Scorer().ScoreAsync(UserA, Application(income: 3_800m), Ct);

        Assert.True(outcome.Approved);
        Assert.False(Rule(outcome, "StressTest").Passed);
    }

    [Fact]
    public async Task ScoreAsync_BlockedUser_IsRejectedForCreditScore()
    {
        var options = new MortgageOptions();
        options.CreditBureau.BlockedUserIds.Add(UserB);

        var outcome = await Scorer(options).ScoreAsync(UserB, Application(), Ct);

        Assert.False(outcome.Approved);
        Assert.Equal(["Credit score 450 is below the minimum of 600."], outcome.RejectionReasons);
    }

    [Theory]
    [InlineData(624, true)]  // UserA's score equals the minimum
    [InlineData(625, false)]
    public async Task ScoreAsync_CreditScoreAtMinimum_Passes(int minScore, bool passed)
    {
        var options = new MortgageOptions();
        options.CreditBureau.MinScore = minScore;

        var outcome = await Scorer(options).ScoreAsync(UserA, Application(), Ct);

        Assert.Equal(passed, Rule(outcome, "CreditBureau").Passed);
    }

    [Fact]
    public async Task ScoreAsync_SeveralRulesFail_ListsEveryReasonInOrder()
    {
        var options = new MortgageOptions();
        options.CreditBureau.BlockedUserIds.Add(UserB);

        var outcome = await Scorer(options).ScoreAsync(UserB, Application(property: 210_000m, income: 2_000m), Ct);

        Assert.Equal(3, outcome.RejectionReasons.Count);
        Assert.StartsWith("Credit score", outcome.RejectionReasons[0]);
        Assert.StartsWith("Debt-to-income", outcome.RejectionReasons[1]);
        Assert.Equal("Loan-to-value ratio 95.24 % is above the 85 % limit.", outcome.RejectionReasons[2]);
    }

    [Theory]
    [InlineData(0, 250_000, 4_800)]
    [InlineData(200_000, 0, 4_800)]
    [InlineData(200_000, 250_000, 0)]
    public async Task ScoreAsync_ZeroAmountPropertyOrIncome_Throws(int amount, int property, int income)
    {
        var data = new MortgageApplicationData(Guid.NewGuid(), property, 0, amount, 300, MortgagePurpose.Primary, income, 0, "doc", true);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Scorer().ScoreAsync(UserA, data, Ct));
    }

    [Fact]
    public async Task Outcome_ApplyTo_CopiesReportAndHeadlineNumbers()
    {
        var outcome = await Scorer().ScoreAsync(UserA, Application(), Ct);
        var mortgage = Mortgage.Submit(UserA, Application(), new StateChange(DateTimeOffset.UnixEpoch, "test"));

        outcome.ApplyTo(mortgage);

        Assert.Same(outcome.Report, mortgage.ScoringReport);
        Assert.Equal((624, 0.275481m, 0.8m, 0.324375m), (mortgage.CreditScore!.Value, mortgage.DtiRatio!.Value, mortgage.LtvRatio!.Value, mortgage.StressDtiRatio!.Value));
    }
}
