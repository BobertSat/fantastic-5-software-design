using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace EuroGlobe.Investments.Tests.MarketData;

// The display rate for the dashboard header (ADR-I012): cached for an hour, last known rate when the ECB API fails.
public sealed class ExchangeRateServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeClock _clock = new(Now);
    private readonly ExchangeRateCache _cache = new();
    private readonly SwitchableFxSource _source = new();

    private sealed class SwitchableFxSource : IFxRateSource
    {
        public decimal Rate { get; set; } = 1.08m;

        public bool Fail { get; set; }

        public bool Hang { get; set; }

        public int Calls { get; private set; }

        public async Task<decimal> GetRateAsync(string from, string to, CancellationToken cancellationToken)
        {
            Calls++;
            if (Hang)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return Fail ? throw new MarketDataException("ECB down") : Rate;
        }
    }

    private ExchangeRateService Service() =>
        new(_source, _cache, _clock, NullLogger<ExchangeRateService>.Instance) { SourceTimeout = TimeSpan.FromMilliseconds(50) };

    [Fact]
    public async Task Fetched_IsFreshAndUppercased()
    {
        var rate = await Service().GetRateAsync("eur", "usd");

        Assert.Equal(new ExchangeRate("EUR", "USD", 1.08m, Now, false), rate);
    }

    [Fact]
    public async Task WithinAnHour_TheCachedRateIsUsedWithoutCallingTheApi()
    {
        await Service().GetRateAsync("EUR", "USD");
        _source.Rate = 1.10m;
        _clock.UtcNow = Now.AddMinutes(59);

        var rate = await Service().GetRateAsync("EUR", "USD");

        Assert.Equal((1.08m, false, 1), (rate.Rate, rate.IsStale, _source.Calls));
    }

    [Fact]
    public async Task AfterAnHour_FetchedAgain()
    {
        await Service().GetRateAsync("EUR", "USD");
        _source.Rate = 1.10m;
        _clock.UtcNow = Now.AddHours(1);

        var rate = await Service().GetRateAsync("EUR", "USD");

        Assert.Equal((1.10m, Now.AddHours(1), 2), (rate.Rate, rate.AsOf, _source.Calls));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceFailsOrHangs_TheLastKnownRateIsStale(bool hang)
    {
        await Service().GetRateAsync("EUR", "USD");
        (_source.Fail, _source.Hang) = (!hang, hang);
        _clock.UtcNow = Now.AddHours(5);

        var rate = await Service().GetRateAsync("EUR", "USD");

        Assert.Equal(new ExchangeRate("EUR", "USD", 1.08m, Now, true), rate);
    }

    [Fact]
    public async Task SourceFails_NoRateKnown_Throws()
    {
        _source.Fail = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().GetRateAsync("EUR", "USD"));
    }

    [Fact]
    public async Task SourceFails_LastRateOlderThanADay_Throws()
    {
        await Service().GetRateAsync("EUR", "USD");
        _source.Fail = true;
        _clock.UtcNow = Now.AddHours(25);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().GetRateAsync("EUR", "USD"));
    }

    [Fact]
    public async Task CallerCancels_IsNotHiddenAsAFallback()
    {
        await Service().GetRateAsync("EUR", "USD");
        _source.Hang = true;
        _clock.UtcNow = Now.AddHours(2);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GetRateAsync("EUR", "USD", cancelled.Token));
    }

    [Fact]
    public void Registered_WithOneCacheForTheWholeApp()
    {
        using var provider = TestSupport.BuildModule();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        Assert.IsType<ExchangeRateService>(first.ServiceProvider.GetRequiredService<IExchangeRateService>());
        Assert.Same(first.ServiceProvider.GetRequiredService<ExchangeRateCache>(), second.ServiceProvider.GetRequiredService<ExchangeRateCache>());
    }
}
