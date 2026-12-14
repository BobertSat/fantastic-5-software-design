using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;
using EuroGlobe.Leasing.Persistence;
using EuroGlobe.Leasing.Tests.Postgres;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Leasing.Tests.Application;

[Collection(PostgresCollection.Name)]
public sealed class LeasingServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private LeasingHarness _harness = null!;
    private Guid _user;
    private Guid _account;

    public async Task InitializeAsync()
    {
        _harness = new LeasingHarness(await postgres.CreateDatabaseAsync());
        _user = _harness.CurrentUser.UserId!.Value;
        _account = _harness.Accounts.AddAccount(_user, 10_000m);
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private LeasingQuoteRequest SpecQuote(Guid? vehicleId = null, Guid? accountId = null) =>
        new(vehicleId ?? VehicleSeed.AudiQ4Id, accountId ?? _account, 36, 20_000, 5_620m, BaseInsuranceType.FullKasko, false, false);

    private Task<LeasingContractView> QuoteAsync(LeasingQuoteRequest? request = null) =>
        _harness.RunAsync(s => s.CreateQuoteAsync(request ?? SpecQuote()));

    private Task<ApprovalResultView> ApproveAsync(Guid id, string code = FakeScaService.ValidCode) =>
        _harness.RunAsync(s => s.ApproveAsync(id, code));

    private Task<LeasingContract> LoadAsync(Guid id) =>
        _harness.QueryAsync(db => db.Contracts.AsNoTracking().SingleAsync(c => c.Id == id));

    private Task<int> ContractCountAsync() => _harness.QueryAsync(db => db.Contracts.CountAsync());

    private static async Task<object> CaptureAsync(Func<Task<ApprovalResultView>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    [Fact]
    public async Task GetCatalog_ListsTheSeededCarsByModel()
    {
        var catalog = await _harness.RunAsync(s => s.GetCatalogAsync());

        Assert.Equal(
            new[] { "Audi Q4 45 e-tron", "Porsche Taycan 4S", "Tesla Model 3 Long Range", "Volkswagen ID.4" },
            catalog.Select(v => v.Model));
    }

    [Fact]
    public async Task CreateQuote_SpecExample_SavesDraftWithFeeAndAudits()
    {
        var quote = await QuoteAsync();

        Assert.Equal(LeasingState.Draft, quote.Status);
        Assert.Equal(428.42m, quote.MonthlyFee);
        Assert.Equal(LeasingHarness.Now, quote.CreatedAt);
        var stored = await LoadAsync(quote.Id);
        Assert.Equal((_user, _account, LeasingState.Draft, 428.42m), (stored.UserId, stored.AccountId, stored.State, stored.MonthlyFee));
        var audit = Assert.Single(_harness.Audit.Entries);
        Assert.Equal((_user, "LEASING_QUOTE_CREATED", "LeasingContract", quote.Id.ToString()),
            (audit.UserId, audit.Action, audit.EntityType, audit.EntityId));
        Assert.Empty(_harness.Accounts.Debits);
    }

    [Fact]
    public async Task CreateQuote_WithAddOns_StoresAndPricesThem()
    {
        var quote = await QuoteAsync(SpecQuote() with { ExtendedWarranty = true, TravelCoverage = true });

        Assert.True(quote.ExtendedWarranty);
        Assert.True(quote.TravelCoverage);
        Assert.Equal(83m, quote.InsuranceMonthlyPrice);
        Assert.Equal(451.42m, quote.MonthlyFee);
    }

    [Fact]
    public async Task CreateQuote_WithoutUser_IsUnauthenticated()
    {
        _harness.CurrentUser.UserId = null;

        await Assert.ThrowsAsync<LeasingUnauthenticatedException>(() => QuoteAsync());
        Assert.Equal(0, await ContractCountAsync());
    }

    [Fact]
    public async Task CreateQuote_KycNotVerified_IsRefusedAndNothingSaved()
    {
        var unverified = Guid.NewGuid();
        _harness.CurrentUser.UserId = unverified;
        var account = _harness.Accounts.AddAccount(unverified, 1_000m);

        var ex = await Assert.ThrowsAsync<LeasingRuleViolationException>(() => QuoteAsync(SpecQuote(accountId: account)));

        Assert.Equal("KYC_INCOMPLETE", ex.Code);
        Assert.Equal(0, await ContractCountAsync());
    }

    [Fact]
    public async Task CreateQuote_VerifiedByTheIdentityModule_IsAllowed()
    {
        var user = Guid.NewGuid();
        _harness.Kyc.Verify(user);
        _harness.CurrentUser.UserId = user;

        var quote = await QuoteAsync(SpecQuote(accountId: _harness.Accounts.AddAccount(user, 1_000m)));

        Assert.Equal(LeasingState.Draft, quote.Status);
    }

    [Fact]
    public async Task CreateQuote_UnknownVehicle_IsNotFound()
    {
        var ex = await Assert.ThrowsAsync<LeasingNotFoundException>(() => QuoteAsync(SpecQuote(vehicleId: Guid.NewGuid())));

        Assert.Equal("VEHICLE_NOT_FOUND", ex.Code);
    }

    [Fact]
    public async Task CreateQuote_InvalidConfiguration_ReportsEveryErrorAndSavesNothing()
    {
        var request = SpecQuote() with { TermMonths = null, AnnualKm = 25_000, Insurance = null };

        var ex = await Assert.ThrowsAsync<LeasingValidationException>(() => QuoteAsync(request));

        Assert.Equal(new[] { "annualKm", "insurance", "termMonths" }, ex.Errors.Keys.Order());
        Assert.Equal(0, await ContractCountAsync());
    }

    [Fact]
    public async Task CreateQuote_AccountOfAnotherUser_IsRefused()
    {
        var strangersAccount = _harness.Accounts.AddAccount(Guid.NewGuid(), 1_000m);

        var ex = await Assert.ThrowsAsync<LeasingRuleViolationException>(() => QuoteAsync(SpecQuote(accountId: strangersAccount)));

        Assert.Equal("ACCOUNT_NOT_OWNED", ex.Code);
        Assert.Equal(0, await ContractCountAsync());
    }

    [Fact]
    public async Task CreateQuote_NonEuroAccount_IsRefused()
    {
        var usdAccount = _harness.Accounts.AddAccount(_user, 1_000m, "USD");

        var ex = await Assert.ThrowsAsync<LeasingRuleViolationException>(() => QuoteAsync(SpecQuote(accountId: usdAccount)));

        Assert.Equal("ACCOUNT_CURRENCY", ex.Code);
    }

    [Fact]
    public async Task Approve_AllChecksPass_DebitsDownPaymentAndFirstPaymentTogether_AndActivates()
    {
        var quote = await QuoteAsync();

        var result = await ApproveAsync(quote.Id);

        var today = DateOnly.FromDateTime(LeasingHarness.Now.UtcDateTime);
        Assert.Equal((LeasingState.Active, 428.42m, (DateOnly?)today.AddMonths(1), (string?)null, (ApprovalCheck?)null),
            (result.Status, result.MonthlyFee, result.NextBillingDate, result.RejectionReason, result.FailedCheck));
        var debit = Assert.Single(_harness.Accounts.Debits);
        Assert.Equal((_account, 6_048.42m, (Guid?)quote.Id), (debit.AccountId, debit.Amount, debit.Reference));
        Assert.Equal(
            new[]
            {
                new LedgerLine(5_620m, LedgerEntryType.Withdrawal, $"Leasing {quote.Id} down payment"),
                new LedgerLine(428.42m, LedgerEntryType.Withdrawal, $"Leasing {quote.Id} payment 1"),
            },
            debit.Lines);
        Assert.Equal(10_000m - 6_048.42m, _harness.Accounts.BalanceOf(_account));

        var stored = await LoadAsync(quote.Id);
        Assert.Equal((LeasingState.Active, 1, (DateOnly?)today, (DateOnly?)today.AddMonths(1), (DateOnly?)today),
            (stored.State, stored.PaymentsMade, stored.BillingAnchor, stored.NextBillingDate, stored.LastPaymentOn));
        var audit = _harness.Audit.Entries[^1];
        Assert.Equal(("LEASING_APPROVED", "Down payment 5620.00 EUR, payment 1 of 36: 428.42 EUR"), (audit.Action, audit.Details));
    }

    [Fact]
    public async Task Approve_BalanceCoversTheFeeButNotTheDownPayment_IsRejected_AndTakesNoMoney()
    {
        _harness.Accounts.SetBalance(_account, 1_000m);
        var quote = await QuoteAsync();

        var result = await ApproveAsync(quote.Id);

        Assert.Equal((LeasingState.Rejected, "Insufficient balance for the down payment and first payment"),
            (result.Status, result.RejectionReason));
        Assert.Empty(_harness.Accounts.Debits);
        Assert.Equal(1_000m, _harness.Accounts.BalanceOf(_account));
    }

    [Fact]
    public async Task Approve_ZeroDownPayment_DebitsOnlyPaymentOne()
    {
        var quote = await QuoteAsync(SpecQuote() with { DownPayment = 0m });

        var result = await ApproveAsync(quote.Id);

        Assert.Equal(LeasingState.Active, result.Status);
        var line = Assert.Single(Assert.Single(_harness.Accounts.Debits).Lines);
        Assert.Equal((result.MonthlyFee, $"Leasing {quote.Id} payment 1"), (line.Amount, line.Description));
        Assert.Equal(10_000m - result.MonthlyFee, _harness.Accounts.BalanceOf(_account));
    }

    [Fact]
    public async Task Approve_WrongTotp_IsForbidden_NoMoneyTaken_StaysDraft()
    {
        var quote = await QuoteAsync();

        await Assert.ThrowsAsync<InvalidTotpException>(() => ApproveAsync(quote.Id, "000000"));

        Assert.Empty(_harness.Accounts.Debits);
        Assert.Equal(LeasingState.Draft, (await LoadAsync(quote.Id)).State);
    }

    [Fact]
    public async Task Approve_NotDraft_IsConflict_AndChargesNothingMore()
    {
        var quote = await QuoteAsync();
        await ApproveAsync(quote.Id);

        var ex = await Assert.ThrowsAsync<InvalidLeasingStateException>(() => ApproveAsync(quote.Id));

        Assert.Equal(LeasingState.Active, ex.State);
        Assert.Single(_harness.Accounts.Debits);
    }

    public static TheoryData<string, string, ApprovalCheck> Rejections => new()
    {
        { "balance", "Insufficient balance for the down payment and first payment", ApprovalCheck.Balance },
        { "insurer", "Insurer declined: vehicle value above insurable limit", ApprovalCheck.Insurance },
        { "dealer", "Dealer: vehicle not available", ApprovalCheck.Dealer },
    };

    [Theory]
    [MemberData(nameof(Rejections))]
    public async Task Approve_FailedCheck_RejectsWithReasonAndNamesTheCheck_AndTakesNoMoney(string failingCheck, string reason, ApprovalCheck check)
    {
        var vehicle = failingCheck switch
        {
            "insurer" => VehicleSeed.PorscheTaycanId,
            "dealer" => VehicleSeed.VolkswagenId4Id,
            _ => VehicleSeed.AudiQ4Id,
        };
        var balance = failingCheck == "balance" ? 100m : 10_000m;
        _harness.Accounts.SetBalance(_account, balance);
        var quote = await QuoteAsync(SpecQuote(vehicleId: vehicle) with { DownPayment = 0m });

        var result = await ApproveAsync(quote.Id);

        Assert.Equal((LeasingState.Rejected, reason, (DateOnly?)null, (ApprovalCheck?)check),
            (result.Status, result.RejectionReason, result.NextBillingDate, result.FailedCheck));
        Assert.Equal(check, (await _harness.RunAsync(s => s.GetAsync(quote.Id))).FailedCheck);
        Assert.Empty(_harness.Accounts.Debits);
        Assert.Equal(balance, _harness.Accounts.BalanceOf(_account));
        var stored = await LoadAsync(quote.Id);
        Assert.Equal((LeasingState.Rejected, reason, 0), (stored.State, stored.RejectionReason, stored.PaymentsMade));
        var audit = _harness.Audit.Entries[^1];
        Assert.Equal(("LEASING_REJECTED", reason), (audit.Action, audit.Details));
    }

    // The account's code decides the answer; the contract stays a draft whatever the reason.
    [Theory]
    [InlineData(AccountOperationException.InsufficientFunds, "INSUFFICIENT_FUNDS")]
    [InlineData(AccountOperationException.AccountNotActive, "ACCOUNT_NOT_ACTIVE")]
    [InlineData(AccountOperationException.GroupAccountDebit, "PAYMENT_FAILED")]
    [InlineData(AccountOperationException.ConcurrentUpdate, "PAYMENT_FAILED")]
    public async Task Approve_DebitRefusedByTheAccount_Is422WithItsCode_StaysDraft(string accountCode, string leasingCode)
    {
        var quote = await QuoteAsync();
        _harness.Accounts.DebitFailure = new AccountOperationException(accountCode, "Refused.");

        var ex = await Assert.ThrowsAsync<LeasingRuleViolationException>(() => ApproveAsync(quote.Id));

        Assert.Equal(leasingCode, ex.Code);
        Assert.IsType<AccountOperationException>(ex.InnerException);
        var stored = await LoadAsync(quote.Id);
        Assert.Equal((LeasingState.Draft, 0, (DateOnly?)null), (stored.State, stored.PaymentsMade, stored.NextBillingDate));
        Assert.DoesNotContain(_harness.Audit.Entries, e => e.Action == "LEASING_APPROVED");
        Assert.Contains(_harness.Logs.Lines, l => l.Contains(accountCode, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Approve_PaymentFailed_NamesTheAccountsCode()
    {
        var quote = await QuoteAsync();
        _harness.Accounts.DebitFailure = new AccountOperationException(AccountOperationException.GroupAccountDebit, "Refused.");

        var ex = await Assert.ThrowsAsync<LeasingRuleViolationException>(() => ApproveAsync(quote.Id));

        Assert.Contains("(GROUP_ACCOUNT_DEBIT)", ex.Message);
    }

    [Fact]
    public async Task Approve_BalanceReadRefusedByTheAccount_IsMappedToo_StaysDraft()
    {
        var quote = await QuoteAsync();
        _harness.Accounts.BalanceFailure = new AccountOperationException(AccountOperationException.AccountNotActive, "Blocked.");

        var ex = await Assert.ThrowsAsync<LeasingRuleViolationException>(() => ApproveAsync(quote.Id));

        Assert.Equal("ACCOUNT_NOT_ACTIVE", ex.Code);
        Assert.Equal(LeasingState.Draft, (await LoadAsync(quote.Id)).State);
        Assert.Empty(_harness.Accounts.Debits);
    }

    [Fact]
    public async Task Approve_UnexpectedError_IsNotSwallowed_StaysDraft_NoAudit()
    {
        var quote = await QuoteAsync();
        _harness.Accounts.DebitFailure = new InvalidOperationException("A bug in the accounts module.");

        await Assert.ThrowsAsync<InvalidOperationException>(() => ApproveAsync(quote.Id));

        Assert.Equal(LeasingState.Draft, (await LoadAsync(quote.Id)).State);
        Assert.DoesNotContain(_harness.Audit.Entries, e => e.Action == "LEASING_APPROVED");
    }

    [Fact]
    public async Task CreateQuote_GroupAccount_IsNotEligible()
    {
        var vaultAccount = _harness.Accounts.AddAccount(_user, 10_000m, type: "Group");

        var ex = await Assert.ThrowsAsync<LeasingRuleViolationException>(() => QuoteAsync(SpecQuote(accountId: vaultAccount)));

        Assert.Equal("ACCOUNT_NOT_ELIGIBLE", ex.Code);
        Assert.Equal(0, await ContractCountAsync());
    }

    [Fact]
    public async Task Approve_AfterFailedDebit_CanBeRetried()
    {
        var quote = await QuoteAsync();
        _harness.Accounts.DebitFailure = new AccountOperationException(AccountOperationException.AccountNotActive, "Account is frozen.");
        await Assert.ThrowsAsync<LeasingRuleViolationException>(() => ApproveAsync(quote.Id));
        _harness.Accounts.DebitFailure = null;

        var result = await ApproveAsync(quote.Id);

        Assert.Equal(LeasingState.Active, result.Status);
        Assert.Single(_harness.Accounts.Debits);
    }

    [Fact]
    public async Task Approve_Cancelled_PropagatesAndStaysDraft()
    {
        var quote = await QuoteAsync();
        _harness.Accounts.DebitFailure = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => ApproveAsync(quote.Id));

        Assert.Equal(LeasingState.Draft, (await LoadAsync(quote.Id)).State);
    }

    [Fact]
    public async Task Approve_SomeoneElsesContract_IsNotFound_BeforeTheCodeIsChecked()
    {
        var quote = await QuoteAsync();
        _harness.CurrentUser.UserId = Guid.NewGuid();

        var ex = await Assert.ThrowsAsync<LeasingNotFoundException>(() => ApproveAsync(quote.Id));

        Assert.Equal("LEASING_NOT_FOUND", ex.Code);
        Assert.Equal(0, _harness.Sca.Calls);
        Assert.Empty(_harness.Accounts.Debits);
    }

    [Fact]
    public async Task Approve_UnknownContract_IsNotFound()
    {
        await Assert.ThrowsAsync<LeasingNotFoundException>(() => ApproveAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Approve_WithoutUser_IsUnauthenticated()
    {
        var quote = await QuoteAsync();
        _harness.CurrentUser.UserId = null;

        await Assert.ThrowsAsync<LeasingUnauthenticatedException>(() => ApproveAsync(quote.Id));
    }

    [Fact]
    public async Task Approve_TwiceAtTheSameTime_DebitsOnce_AndTheOtherIsAConflict()
    {
        // Enough for two approvals, so a broken lock would show up as a second debit, not a failed one.
        _harness.Accounts.SetBalance(_account, 20_000m);
        var quote = await QuoteAsync();
        // Holds the first approval inside its row lock long enough for the second one to arrive.
        _harness.Sca.Delay = TimeSpan.FromMilliseconds(300);

        var attempts = await Task.WhenAll(
            Task.Run(() => CaptureAsync(() => ApproveAsync(quote.Id))),
            Task.Run(() => CaptureAsync(() => ApproveAsync(quote.Id))));

        Assert.Single(attempts, a => a is ApprovalResultView { Status: LeasingState.Active });
        Assert.Single(attempts, a => a is InvalidLeasingStateException);
        Assert.Single(_harness.Accounts.Debits);
    }

    [Fact]
    public async Task GetMyContracts_ListsOnlyMine_NewestFirst()
    {
        var first = await QuoteAsync();
        _harness.Clock.UtcNow = LeasingHarness.Now.AddMinutes(5);
        var second = await QuoteAsync();
        var stranger = Guid.NewGuid();
        _harness.Kyc.Verify(stranger);
        _harness.CurrentUser.UserId = stranger;
        await QuoteAsync(SpecQuote(accountId: _harness.Accounts.AddAccount(stranger, 1_000m)));
        _harness.CurrentUser.UserId = _user;

        var mine = await _harness.RunAsync(s => s.GetMyContractsAsync());

        Assert.Equal(new[] { second.Id, first.Id }, mine.Select(c => c.Id));
    }

    [Fact]
    public async Task Get_OwnContract_ReturnsIt()
    {
        var quote = await QuoteAsync();

        var contract = await _harness.RunAsync(s => s.GetAsync(quote.Id));

        Assert.Equal(quote, contract);
    }

    [Fact]
    public async Task Get_SomeoneElsesContract_IsNotFound()
    {
        var quote = await QuoteAsync();
        _harness.CurrentUser.UserId = Guid.NewGuid();

        await Assert.ThrowsAsync<LeasingNotFoundException>(() => _harness.RunAsync(s => s.GetAsync(quote.Id)));
    }

    [Fact]
    public async Task GetMyContracts_WithoutUser_IsUnauthenticated()
    {
        _harness.CurrentUser.UserId = null;

        await Assert.ThrowsAsync<LeasingUnauthenticatedException>(() => _harness.RunAsync(s => s.GetMyContractsAsync()));
    }
}
