using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Repositories;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Accounts.Tests.TestDoubles;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Accounts.Tests.Postgres;

// Each step runs in its own scope (its own DbContext), like separate HTTP requests, so values must really be stored.
[Collection(PostgresCollection.Name)]
public class AccountsPostgresTests(PostgresFixture postgres)
{
    private readonly FakeClock _clock = new();

    private static async Task<T> InScopeAsync<T>(ServiceProvider provider, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = provider.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    private static Task<Guid> OpenAsync(ServiceProvider provider, decimal funds = 0m, string currency = "EUR")
        => InScopeAsync(provider, async sp =>
        {
            var account = await sp.GetRequiredService<AccountManagementService>().CreateAsync(Guid.NewGuid(), currency);
            if (funds > 0)
            {
                await sp.GetRequiredService<IAccountService>().CreditAsync(account.Id, funds, "seed");
            }

            return account.Id;
        });

    private static Task<decimal> BalanceAsync(ServiceProvider provider, Guid accountId)
        => InScopeAsync(provider, sp => sp.GetRequiredService<IAccountService>().GetBalanceAsync(accountId));

    private static Task<IReadOnlyList<Transaction>> LedgerAsync(ServiceProvider provider, Guid accountId)
        => InScopeAsync(provider, sp => sp.GetRequiredService<ITransactionRepository>().ListByAccountAsync(accountId));

    [Fact]
    public async Task OpenedAccountAndDeposit_AreStored()
    {
        await using var provider = await postgres.CreateModuleAsync(_clock);

        var id = await OpenAsync(provider, 100m);

        Assert.Equal(100m, await BalanceAsync(provider, id));
        var entry = Assert.Single(await LedgerAsync(provider, id));
        Assert.Equal(TransactionType.Deposit, entry.Type);
        Assert.Equal(_clock.UtcNow, entry.CreatedAt);
    }

    [Fact]
    public async Task InternalTransfer_StoresBothBalancesAndBothLedgerEntries()
    {
        await using var provider = await postgres.CreateModuleAsync(_clock);
        var from = await OpenAsync(provider, 100m);
        var to = await OpenAsync(provider);
        var toIban = (await InScopeAsync(provider, sp => sp.GetRequiredService<AccountManagementService>().GetAsync(to)))!.Iban;

        var transferId = await InScopeAsync(provider, sp =>
            sp.GetRequiredService<IAccountService>().TransferAsync(from, toIban, 30m, "EUR", "123456"));

        Assert.Equal(70m, await BalanceAsync(provider, from));
        Assert.Equal(30m, await BalanceAsync(provider, to));
        Assert.Equal(transferId, (await LedgerAsync(provider, from)).Last().Reference);
        Assert.Equal(transferId, Assert.Single(await LedgerAsync(provider, to)).Reference);
    }

    [Fact]
    public async Task MultiLineDebit_KeepsTheLedgerInWritingOrder()
    {
        await using var provider = await postgres.CreateModuleAsync(_clock);
        var id = await OpenAsync(provider, 10m);

        await InScopeAsync(provider, async sp =>
        {
            await sp.GetRequiredService<IAccountService>().DebitAsync(id,
            [
                new LedgerLine(2.40m, LedgerEntryType.CardPayment, "coffee"),
                new LedgerLine(0.60m, LedgerEntryType.RoundUp, "round-up"),
            ], Guid.NewGuid());
            return true;
        });

        Assert.Equal([TransactionType.Deposit, TransactionType.CardPayment, TransactionType.RoundUp],
            (await LedgerAsync(provider, id)).Select(t => t.Type));
        Assert.Equal(7m, await BalanceAsync(provider, id));
    }

    [Fact]
    public async Task Ledger_NewestFirst_StartsWithTheLatestEntry()
    {
        await using var provider = await postgres.CreateModuleAsync(_clock);
        var id = await OpenAsync(provider, 10m);
        await InScopeAsync(provider, async sp =>
        {
            await sp.GetRequiredService<IAccountService>().DebitAsync(id, 2.40m, "coffee");
            return true;
        });

        var newest = await InScopeAsync(provider, sp =>
            sp.GetRequiredService<ITransactionRepository>().ListByAccountAsync(id, take: 1, newestFirst: true));

        Assert.Equal("coffee", Assert.Single(newest).Description);
    }

    [Fact]
    public async Task Debit_IsAllOrNothing_WhenTheDatabaseRejectsALine()
    {
        await using var provider = await postgres.CreateModuleAsync(_clock);
        var id = await OpenAsync(provider, 10m);

        await Assert.ThrowsAnyAsync<Exception>(() => InScopeAsync(provider, async sp =>
        {
            await sp.GetRequiredService<IAccountService>().DebitAsync(id,
            [
                new LedgerLine(2m, LedgerEntryType.CardPayment, "fits"),
                new LedgerLine(1m, LedgerEntryType.RoundUp, new string('x', 501)), // longer than the column allows
            ]);
            return true;
        }));

        Assert.Equal(10m, await BalanceAsync(provider, id));
        Assert.Single(await LedgerAsync(provider, id));
    }

    [Fact]
    public async Task TwoRequestsChangingTheSameAccount_TheSecondIsRejected()
    {
        await using var provider = await postgres.CreateModuleAsync(_clock);
        var id = await OpenAsync(provider, 100m);
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();
        var firstRepo = first.ServiceProvider.GetRequiredService<IAccountRepository>();
        var secondRepo = second.ServiceProvider.GetRequiredService<IAccountRepository>();
        var seenByFirst = (await firstRepo.GetByIdAsync(id))!;
        var seenBySecond = (await secondRepo.GetByIdAsync(id))!;

        seenByFirst.Debit(30m);
        await firstRepo.UpdateAsync(seenByFirst);
        seenBySecond.Debit(80m);
        var error = await Assert.ThrowsAsync<AccountConcurrencyException>(() => secondRepo.UpdateAsync(seenBySecond));

        Assert.Equal(AccountOperationException.ConcurrentUpdate, error.Code);
        Assert.Equal(70m, await BalanceAsync(provider, id));
    }

    [Fact]
    public async Task ReservedPayout_IsStored_AndTheSameReferenceDoesNotPayTwice()
    {
        await using var provider = await postgres.CreateModuleAsync(_clock);
        var vault = await InScopeAsync(provider, async sp =>
        {
            var accounts = sp.GetRequiredService<IAccountService>();
            var group = await accounts.OpenGroupAccountAsync(Guid.NewGuid(), "EUR");
            await accounts.CreditAsync(group.Id, 100m, "deposit");
            await accounts.ReserveAsync(group.Id, 40m);
            return group.Id;
        });
        var reference = Guid.NewGuid();

        for (var i = 0; i < 2; i++)
        {
            await InScopeAsync(provider, sp =>
                sp.GetRequiredService<IAccountService>().TransferReservedAsync(vault, "DE89370400440532013000", 40m, reference));
        }

        Assert.Equal(60m, await BalanceAsync(provider, vault));
        Assert.Equal(60m, await InScopeAsync(provider, sp => sp.GetRequiredService<IAccountService>().GetAvailableBalanceAsync(vault)));
        Assert.Equal(2, (await LedgerAsync(provider, vault)).Count);
    }

    [Fact]
    public async Task AccountsList_AndCompositeBalance_ComeFromTheDatabase()
    {
        await using var provider = await postgres.CreateModuleAsync(_clock);
        var owner = Guid.NewGuid();
        await InScopeAsync(provider, async sp =>
        {
            var management = sp.GetRequiredService<AccountManagementService>();
            var accounts = sp.GetRequiredService<IAccountService>();
            foreach (var (currency, amount) in new[] { ("EUR", 100m), ("EUR", 50m), ("USD", 20m) })
            {
                var account = await management.CreateAsync(owner, currency);
                await accounts.CreditAsync(account.Id, amount, "seed");
            }

            return true;
        });

        Assert.Equal(3, (await InScopeAsync(provider, sp => sp.GetRequiredService<IAccountService>().GetAccountsAsync(owner))).Count);
        Assert.Equal([new CurrencyBalance("EUR", 150m), new CurrencyBalance("USD", 20m)],
            await InScopeAsync(provider, sp => sp.GetRequiredService<AccountManagementService>().GetBalancesByCurrencyAsync(owner)));
    }
}
