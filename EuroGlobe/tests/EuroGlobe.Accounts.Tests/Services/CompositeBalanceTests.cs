using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Services;

namespace EuroGlobe.Accounts.Tests.Services;

public class CompositeBalanceTests
{
    private readonly ServiceEnv _env = new();

    [Fact]
    public async Task Balances_AreSummedPerCurrency_WithoutConverting()
    {
        var owner = Guid.NewGuid();
        await _env.NewAccountAsync(100m, "EUR", owner);
        await _env.NewAccountAsync(50.25m, "EUR", owner);
        await _env.NewAccountAsync(20m, "USD", owner);
        await _env.NewAccountAsync(999m, "EUR");

        var balances = await _env.Management.GetBalancesByCurrencyAsync(owner);

        Assert.Equal([new CurrencyBalance("EUR", 150.25m), new CurrencyBalance("USD", 20m)], balances);
    }

    [Fact]
    public async Task UserWithoutAccounts_HasNoBalances()
        => Assert.Empty(await _env.Management.GetBalancesByCurrencyAsync(Guid.NewGuid()));

    [Theory]
    [InlineData("XYZ")]
    [InlineData("JPY")]
    public async Task Create_WithUnsupportedCurrency_IsRejected(string currency)
    {
        var owner = Guid.NewGuid();

        var error = await Assert.ThrowsAsync<AccountValidationException>(() => _env.Management.CreateAsync(owner, currency));

        Assert.Contains("EUR, USD, GBP", error.Message);
        Assert.Empty(await _env.Management.ListByUserAsync(owner));
    }

    [Theory]
    [InlineData("gbp", "GBP")]
    [InlineData(" usd ", "USD")]
    public async Task Create_WithSupportedCurrency_InAnyCase_Works(string currency, string expected)
        => Assert.Equal(expected, (await _env.Management.CreateAsync(Guid.NewGuid(), currency)).Currency);
}
