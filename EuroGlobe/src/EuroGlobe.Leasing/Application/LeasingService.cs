using System.Globalization;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;
using EuroGlobe.Leasing.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Leasing.Application;

/// <summary>
/// The leasing use cases: catalog, quote, approval and the customer's own contracts (ADR-L004).
/// It applies the facade's decision: it rejects the contract, or takes the down payment and first payment and activates it.
/// </summary>
internal sealed class LeasingService(
    LeasingDbContext db,
    LeasingOptions options,
    PaymentCalculator calculator,
    LeasingFacade facade,
    IAccountService accounts,
    IScaService sca,
    IAuditLog audit,
    ICurrentUser currentUser,
    IKycStatusService kyc,
    IClock clock,
    ILogger<LeasingService> logger) : ILeasingService
{
    internal const string EntityType = "LeasingContract";
    internal const string LeasingCurrency = "EUR";
    internal const string GroupAccountType = "Group";

    public async Task<IReadOnlyList<VehicleView>> GetCatalogAsync(CancellationToken cancellationToken = default) =>
        await db.Vehicles.AsNoTracking()
            .OrderBy(v => v.Model)
            .Select(v => new VehicleView(v.Id, v.Model, v.Vin, v.Price, v.Stock, v.DealerName))
            .ToListAsync(cancellationToken);

    public async Task<LeasingContractView> CreateQuoteAsync(LeasingQuoteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = RequireUser();

        if (!await kyc.IsVerifiedAsync(userId, cancellationToken))
        {
            throw new LeasingRuleViolationException(LeasingRuleViolationException.KycIncomplete,
                "Finish your identity verification (KYC) before applying for a lease.");
        }

        var vehicle = await db.Vehicles.FindAsync([request.VehicleId], cancellationToken)
            ?? throw LeasingNotFoundException.Vehicle(request.VehicleId);

        // A new builder per quote: it holds the configuration of one contract.
        var builder = new LeasingContractBuilder(options, calculator, clock)
            .SetCar(vehicle)
            .SetDownPayment(request.DownPayment ?? 0m)
            .SetInsuranceOption(request.Insurance, AddOns(request))
            .SetCustomer(userId, request.AccountId);
        if (request.TermMonths is { } term)
        {
            builder.SetDurationMonths(term);
        }

        if (request.AnnualKm is { } km)
        {
            builder.SetAnnualMileageLimit(km);
        }

        var contract = builder.Build();
        await RequireOwnEuroAccountAsync(userId, request.AccountId, cancellationToken);

        db.Contracts.Add(contract);
        await db.SaveChangesAsync(cancellationToken);
        await audit.LogAsync(userId, "LEASING_QUOTE_CREATED", EntityType, contract.Id.ToString(),
            $"{vehicle.Model}, {contract.TermMonths} months, {Money(contract.MonthlyFee)} {LeasingCurrency} a month", cancellationToken);

        return ToView(contract);
    }

    public async Task<ApprovalResultView> ApproveAsync(Guid contractId, string totpCode, CancellationToken cancellationToken = default)
    {
        var userId = RequireUser();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Row lock until commit: a second approval of the same contract waits here, then sees it is no longer a draft.
        var contract = await db.Contracts
            .FromSql($"SELECT * FROM leasing.leasing_contracts WHERE id = {contractId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (contract is null || contract.UserId != userId)
        {
            throw LeasingNotFoundException.Contract(contractId);
        }

        if (!await sca.VerifyTotpAsync(userId, totpCode ?? "", cancellationToken))
        {
            throw new InvalidTotpException();
        }

        if (contract.State != LeasingState.Draft)
        {
            throw new InvalidLeasingStateException(contract.State, "approve");
        }

        var vehicle = await db.Vehicles.FindAsync([contract.VehicleId], cancellationToken)
            ?? throw LeasingNotFoundException.Vehicle(contract.VehicleId);

        ApprovalDecision decision;
        try
        {
            decision = await facade.ApproveLeasingAsync(contract, vehicle, cancellationToken);
        }
        catch (AccountOperationException ex)
        {
            throw PaymentRefused(contract.Id, ex);
        }

        if (!decision.Approved)
        {
            contract.Reject(decision.Reason!);
            await audit.LogAsync(userId, "LEASING_REJECTED", EntityType, contract.Id.ToString(), decision.Reason, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ToApproval(contract);
        }

        try
        {
            await LeasingPayments.DebitFirstPaymentAsync(accounts, contract, cancellationToken);
        }
        catch (AccountOperationException ex)
        {
            // Nothing is saved, so the contract stays a draft and can be approved again.
            throw PaymentRefused(contract.Id, ex);
        }

        var today = clock.Today;
        contract.Activate(today);
        contract.RecordPayment(today);

        // The money has moved: finish the bookkeeping even if the request is cancelled now (ADR-L005).
        await audit.LogAsync(userId, "LEASING_APPROVED", EntityType, contract.Id.ToString(),
            $"Down payment {Money(contract.DownPayment)} {LeasingCurrency}, payment 1 of {contract.TermMonths}: {Money(contract.MonthlyFee)} {LeasingCurrency}",
            CancellationToken.None);
        await db.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return ToApproval(contract);
    }

    public async Task<IReadOnlyList<LeasingContractView>> GetMyContractsAsync(CancellationToken cancellationToken = default)
    {
        var userId = RequireUser();
        var contracts = await db.Contracts.AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderByDescending(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        return contracts.Select(ToView).ToList();
    }

    public async Task<LeasingContractView> GetAsync(Guid contractId, CancellationToken cancellationToken = default)
    {
        var userId = RequireUser();
        var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == contractId, cancellationToken);

        // Someone else's contract looks the same as a missing one, so ids can't be probed.
        return contract is not null && contract.UserId == userId
            ? ToView(contract)
            : throw LeasingNotFoundException.Contract(contractId);
    }

    private Guid RequireUser() => currentUser.UserId ?? throw new LeasingUnauthenticatedException();

    // The account's code decides the answer; anything that isn't an AccountOperationException is a bug and stays a 500.
    private LeasingRuleViolationException PaymentRefused(Guid contractId, AccountOperationException ex)
    {
        logger.LogWarning(ex, "First payment for leasing contract {ContractId} refused by the account: {AccountCode}", contractId, ex.Code);
        return ex.Code switch
        {
            AccountOperationException.InsufficientFunds => new(LeasingRuleViolationException.InsufficientFunds,
                "The account doesn't have enough money for the down payment and first payment.", ex),
            AccountOperationException.AccountNotActive => new(LeasingRuleViolationException.AccountNotActive,
                "The account to pay from is not active.", ex),
            _ => new(LeasingRuleViolationException.PaymentFailed,
                $"The down payment and first payment could not be taken ({ex.Code}), so the lease was not activated.", ex),
        };
    }

    private async Task RequireOwnEuroAccountAsync(Guid userId, Guid accountId, CancellationToken cancellationToken)
    {
        var account = (await accounts.GetAccountsAsync(userId, cancellationToken)).FirstOrDefault(a => a.Id == accountId)
            ?? throw new LeasingRuleViolationException(LeasingRuleViolationException.AccountNotOwned,
                "The account to pay from must be one of your own accounts.");

        // A group (vault) account can't be debited: the accounts module refuses it (GROUP_ACCOUNT_DEBIT).
        if (string.Equals(account.Type, GroupAccountType, StringComparison.OrdinalIgnoreCase))
        {
            throw new LeasingRuleViolationException(LeasingRuleViolationException.AccountNotEligible,
                "A shared vault account can't pay a lease; choose one of your own accounts.");
        }

        if (!string.Equals(account.Currency, LeasingCurrency, StringComparison.OrdinalIgnoreCase))
        {
            throw new LeasingRuleViolationException(LeasingRuleViolationException.AccountCurrency,
                $"Leasing fees are paid in {LeasingCurrency}, so the account to pay from must be a {LeasingCurrency} account.");
        }
    }

    private static InsuranceAddOn[] AddOns(LeasingQuoteRequest request)
    {
        var addOns = new List<InsuranceAddOn>();
        if (request.ExtendedWarranty)
        {
            addOns.Add(InsuranceAddOn.ExtendedWarranty);
        }

        if (request.TravelCoverage)
        {
            addOns.Add(InsuranceAddOn.TravelCoverage);
        }

        return [.. addOns];
    }

    private static LeasingContractView ToView(LeasingContract c) => new(
        c.Id, c.VehicleId, c.AccountId, c.State, c.TermMonths, c.AnnualKm, c.VehiclePrice, c.DownPayment, c.ResidualValue,
        c.BaseInsurance, c.HasExtendedWarranty, c.HasTravelCoverage, c.InsuranceMonthlyPrice, c.MonthlyFee, c.PaymentsMade,
        c.NextBillingDate, c.RejectionReason, ApprovalChecks.FailedCheckOf(c.RejectionReason), c.CreatedAt);

    private static ApprovalResultView ToApproval(LeasingContract c) =>
        new(c.Id, c.State, c.MonthlyFee, c.NextBillingDate, c.RejectionReason, ApprovalChecks.FailedCheckOf(c.RejectionReason));

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
