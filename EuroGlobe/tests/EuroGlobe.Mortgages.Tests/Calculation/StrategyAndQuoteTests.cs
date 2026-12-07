using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Euribor;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Tests.Calculation;

public sealed class StrategyAndQuoteTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private sealed class FixedEuribor(decimal rate) : ICentralBankAdapter
    {
        public Task<decimal> GetCurrentEuriborAsync(CancellationToken cancellationToken) => Task.FromResult(rate);
    }

    private static IOptions<MortgageOptions> Defaults() => Options.Create(new MortgageOptions());

    private static MortgageQuoteService QuoteService(decimal euribor = 0.0275m, MortgageOptions? options = null)
    {
        var o = Options.Create(options ?? new MortgageOptions());
        return new MortgageQuoteService(new InterestStrategyFactory(o, new FixedEuribor(euribor)), o);
    }

    // --- Strategies (spec §6.1, Fig. 6) ---

    [Fact]
    public void FixedRateStrategy_PricesWithItsRate()
    {
        IInterestCalculationStrategy strategy = new FixedRateStrategy(0.0365m);

        Assert.Equal(RateType.Fixed, strategy.Type);
        Assert.Equal(0.0365m, strategy.GetAnnualRate());
        Assert.Equal(1_017.41m, strategy.CalculateMonthlyPayment(200_000m, 300));
        Assert.Equal(105_222.16m, strategy.CalculateInterest(200_000m, 300));
    }

    [Fact]
    public void VariableRateStrategy_RateIsEuriborPlusMargin()
    {
        var strategy = new VariableRateStrategy(0.0275m, 0.014m);

        Assert.Equal(RateType.Variable, strategy.Type);
        Assert.Equal((0.0275m, 0.014m), (strategy.Euribor, strategy.Margin));
        Assert.Equal(0.0415m, strategy.GetAnnualRate());
        Assert.Equal(1_072.31m, strategy.CalculateMonthlyPayment(200_000m, 300));
        Assert.Equal(121_692.17m, strategy.CalculateInterest(200_000m, 300));
    }

    [Fact]
    public async Task Factory_BuildsBothStrategiesFromConfigurationAndCurrentEuribor()
    {
        var factory = new InterestStrategyFactory(Defaults(), new FixedEuribor(0.03m));

        var all = await factory.CreateAllAsync(Ct);

        Assert.Equal([RateType.Fixed, RateType.Variable], all.Select(s => s.Type));
        Assert.Equal(0.0365m, all[0].GetAnnualRate());
        Assert.Equal(0.044m, all[1].GetAnnualRate()); // 3.00 % + 1.40 %
    }

    [Fact]
    public async Task Factory_UnknownRateType_Throws()
    {
        var factory = new InterestStrategyFactory(Defaults(), new FixedEuribor(0.03m));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => factory.CreateAsync((RateType)99, Ct));
    }

    [Fact]
    public async Task CentralBankAdapter_Mock_ReturnsConfiguredEuribor()
    {
        var adapter = new ConfiguredCentralBankAdapter(Options.Create(new MortgageOptions { DefaultEuribor = 0.031m }));

        Assert.Equal(0.031m, await adapter.GetCurrentEuriborAsync(Ct));
    }

    // --- Quote (Story 1, SCR-08) ---

    [Fact]
    public async Task QuoteAsync_DefaultRates_MatchesOracleForBothOptions()
    {
        var quote = await QuoteService().QuoteAsync(new QuoteRequest { Amount = 200_000m, TermMonths = 300 }, Ct);

        Assert.Equal((200_000m, 300), (quote.Amount, quote.TermMonths));
        var fixedRate = quote.Options.Single(o => o.RateType == RateType.Fixed);
        Assert.Equal((0.0365m, 1_017.41m, 105_222.16m, 305_222.16m), (fixedRate.AnnualRate, fixedRate.MonthlyPayment, fixedRate.TotalInterest, fixedRate.TotalCost));
        Assert.Null(fixedRate.Euribor);
        Assert.Null(fixedRate.Margin);

        var variable = quote.Options.Single(o => o.RateType == RateType.Variable);
        Assert.Equal((0.0415m, 1_072.31m, 121_692.17m, 321_692.17m), (variable.AnnualRate, variable.MonthlyPayment, variable.TotalInterest, variable.TotalCost));
        Assert.Equal((0.0275m, 0.014m), (variable.Euribor, variable.Margin));
    }

    [Fact]
    public async Task QuoteAsync_EuriborChanges_OnlyVariableOptionMoves()
    {
        var quote = await QuoteService(euribor: 0.0475m).QuoteAsync(new QuoteRequest { Amount = 200_000m, TermMonths = 300 }, Ct);

        Assert.Equal(1_017.41m, quote.Options.Single(o => o.RateType == RateType.Fixed).MonthlyPayment);
        Assert.Equal(1_307.00m, quote.Options.Single(o => o.RateType == RateType.Variable).MonthlyPayment); // 4.75 % + 1.40 %
    }

    [Theory]
    [InlineData(10_000, 60)]       // both minimums
    [InlineData(2_000_000, 360)]   // both maximums
    [InlineData(123_456.78, 61)]
    public async Task QuoteAsync_AtTheLimits_IsAccepted(double amount, int term)
    {
        var quote = await QuoteService().QuoteAsync(new QuoteRequest { Amount = (decimal)amount, TermMonths = term }, Ct);

        Assert.Equal(2, quote.Options.Count);
    }

    [Theory]
    [InlineData(9_999.99, 300, "amount")]
    [InlineData(2_000_000.01, 300, "amount")]
    [InlineData(0, 300, "amount")]
    [InlineData(100_000.001, 300, "amount")]
    [InlineData(100_000, 59, "termMonths")]
    [InlineData(100_000, 361, "termMonths")]
    public async Task QuoteAsync_OutsideLimits_ThrowsValidationNamingTheField(double amount, int term, string field)
    {
        var ex = await Assert.ThrowsAsync<MortgageValidationException>(() =>
            QuoteService().QuoteAsync(new QuoteRequest { Amount = (decimal)amount, TermMonths = term }, Ct));

        Assert.Equal([field], ex.Errors.Keys);
    }

    [Fact]
    public async Task QuoteAsync_BothFieldsInvalid_ReportsBoth()
    {
        var ex = await Assert.ThrowsAsync<MortgageValidationException>(() =>
            QuoteService().QuoteAsync(new QuoteRequest { Amount = 1m, TermMonths = 1 }, Ct));

        Assert.Equal(["amount", "termMonths"], ex.Errors.Keys.Order());
    }

    [Fact]
    public async Task QuoteAsync_UsesConfiguredLimits()
    {
        var options = new MortgageOptions { MinAmount = 50_000m, MinTermMonths = 120 };

        var ex = await Assert.ThrowsAsync<MortgageValidationException>(() =>
            QuoteService(options: options).QuoteAsync(new QuoteRequest { Amount = 40_000m, TermMonths = 100 }, Ct));

        Assert.Contains("50000", ex.Errors["amount"][0]);
        Assert.Contains("120", ex.Errors["termMonths"][0]);
    }
}
