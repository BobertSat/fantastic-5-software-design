using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Dashboard.Tests.TestDoubles;

namespace EuroGlobe.Dashboard.Tests;

// "Yield estimate based on market prices" (ADR-D001).
public sealed class YieldEstimatorTests
{
    private static InvestmentHistoryPoint Point(int daysAgo, decimal value, decimal invested) =>
        new(TestData.Today.AddDays(-daysAgo), value, invested);

    [Fact]
    public void TenPercentOverAYear_IsTenPercentAYear()
    {
        var estimate = YieldEstimator.Estimate([Point(365, 100m, 100m), Point(0, 110m, 100m)], 110m)!;

        Assert.Equal((10.00m, 121.00m, 365, TestData.Today.AddDays(-365), TestData.Today),
            (estimate.AnnualPercent, estimate.ProjectedValueEur, estimate.BasedOnDays, estimate.From, estimate.To));
    }

    [Fact]
    public void OnePercentIn30Days_IsCompoundedToAYear()
    {
        var estimate = YieldEstimator.Estimate([Point(30, 100m, 100m), Point(0, 101m, 100m)], 101m)!;

        // 1.01 ^ (365 / 30) - 1 = 12.87 %
        Assert.Equal((12.87m, 114.00m), (estimate.AnnualPercent, estimate.ProjectedValueEur));
    }

    [Fact]
    public void MoneyAddedMeanwhile_IsNotCountedAsReturn()
    {
        // €100, then €50 more put in; now €150 → the market did nothing.
        var estimate = YieldEstimator.Estimate([Point(60, 100m, 100m), Point(30, 100m, 100m), Point(0, 150m, 150m)], 150m)!;

        Assert.Equal((0m, 150m, 60), (estimate.AnnualPercent, estimate.ProjectedValueEur, estimate.BasedOnDays));
    }

    [Fact]
    public void Loss_IsANegativeYield()
    {
        var estimate = YieldEstimator.Estimate([Point(365, 100m, 100m), Point(0, 80m, 100m)], 80m)!;

        Assert.Equal((-20.00m, 64.00m), (estimate.AnnualPercent, estimate.ProjectedValueEur));
    }

    [Fact]
    public void EverythingLost_IsMinus100()
    {
        var estimate = YieldEstimator.Estimate([Point(40, 100m, 100m), Point(0, 0m, 100m)], 0m)!;

        Assert.Equal((-100.00m, 0m), (estimate.AnnualPercent, estimate.ProjectedValueEur));
    }

    [Fact]
    public void HugeShortTermJump_IsCapped()
    {
        var estimate = YieldEstimator.Estimate([Point(30, 100m, 100m), Point(0, 1000m, 100m)], 1000m)!;

        Assert.Equal(10000.00m, estimate.AnnualPercent);
    }

    [Fact]
    public void LessThanMinDays_NoEstimate()
    {
        Assert.Null(YieldEstimator.Estimate([Point(YieldEstimator.MinDays - 1, 100m, 100m), Point(0, 110m, 100m)], 110m));
    }

    [Fact]
    public void OnePointOrNone_NoEstimate()
    {
        Assert.Null(YieldEstimator.Estimate([], 0m));
        Assert.Null(YieldEstimator.Estimate([Point(0, 100m, 100m)], 100m));
    }

    [Fact]
    public void NothingInvestedAtTheStart_NoEstimate()
    {
        Assert.Null(YieldEstimator.Estimate([Point(40, 0m, 0m), Point(0, 0m, 0m)], 0m));
    }
}
