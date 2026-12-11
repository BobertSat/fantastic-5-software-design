using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EuroGlobe.Investments.Application;

// What a signed-in user can see and change in the investments module (ADR-I007). The caller passes the user id
// from the login token; every read is limited to that user's own data.
public interface IInvestmentService
{
    Task<IReadOnlyList<AssetView>> GetAssetsAsync(CancellationToken cancellationToken = default);

    Task<RoundUpSettingsView> GetRoundUpSettingsAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<RoundUpSettingsView> UpdateRoundUpSettingsAsync(Guid userId, UpdateRoundUpSettings request, CancellationToken cancellationToken = default);

    Task<PortfolioView> GetPortfolioAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OrderView>> GetOrdersAsync(Guid userId, int take, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RoundUpView>> GetRoundUpsAsync(Guid userId, int take, CancellationToken cancellationToken = default);

    Task<PerformanceView> GetPerformanceAsync(Guid userId, int days, CancellationToken cancellationToken = default);

    // SCR-24 "Export Tax CSV Statement": every order of the user, of one calendar year (UTC) or of all time (ADR-I011).
    Task<InvestmentStatement> GetStatementAsync(Guid userId, int? year, CancellationToken cancellationToken = default);
}

internal sealed class InvestmentService(
    InvestmentsDbContext db,
    IAssetCatalog catalog,
    IMarketPriceService prices,
    IKycStatusService kyc,
    IClock clock) : IInvestmentService
{
    public const int MaxTake = 200;
    public const int MaxAllocations = 10;
    public const int MaxDays = 365;

    public async Task<IReadOnlyList<AssetView>> GetAssetsAsync(CancellationToken cancellationToken = default)
    {
        var assets = new List<AssetView>();

        foreach (var asset in catalog.GetAll())
        {
            assets.Add(new AssetView(asset.Symbol, asset.Name, asset.Type, await PriceAsync(asset.Symbol, cancellationToken)));
        }

        return assets;
    }

    public async Task<RoundUpSettingsView> GetRoundUpSettingsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var settings = await db.RoundUpSettings.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId, cancellationToken);

        // Never saved: round-ups are off until the user turns them on (opt-in, ADR-I006).
        if (settings is null)
        {
            settings = RoundUpSettings.CreateDefault(userId);
            settings.Disable();
        }

        return ToView(settings);
    }

    public async Task<RoundUpSettingsView> UpdateRoundUpSettingsAsync(Guid userId, UpdateRoundUpSettings request, CancellationToken cancellationToken = default)
    {
        var allocations = Validate(request);

        // Turning round-ups on lets the bank invest the user's money, so only a KYC-verified customer may do it.
        if (request.Enabled && !await kyc.IsVerifiedAsync(userId, cancellationToken))
        {
            throw new InvestmentRuleException(InvestmentException.KycNotVerified, "Complete identity verification before turning on round-ups.");
        }

        // Two saves at once can both find no row; the second insert then fails and is applied to the first one's row.
        for (var attempt = 1; ; attempt++)
        {
            var settings = await db.RoundUpSettings.SingleOrDefaultAsync(s => s.UserId == userId, cancellationToken);
            if (settings is null)
            {
                settings = RoundUpSettings.CreateDefault(userId);
                db.RoundUpSettings.Add(settings);
            }

            settings.SetMultiplier(request.Multiplier);
            settings.SetAllocations(allocations);
            if (request.Enabled)
            {
                settings.Enable();
            }
            else
            {
                settings.Disable();
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return ToView(settings);
            }
            catch (DbUpdateException ex) when (attempt == 1 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<PortfolioView> GetPortfolioAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var portfolio = await db.Portfolios.AsNoTracking().Include(p => p.Holdings).SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        var holdings = portfolio?.Holdings.Where(h => h.Units > 0).OrderBy(h => h.AssetSymbol).ToList() ?? [];

        var priced = new List<(Holding Holding, PriceView? Price, decimal? Value)>();
        foreach (var holding in holdings)
        {
            var price = await PriceAsync(holding.AssetSymbol, cancellationToken);
            priced.Add((holding, price, price is null ? null : holding.CurrentValue(price.PriceEur)));
        }

        var invested = holdings.Sum(h => h.CostBasisEur);
        var value = priced.Sum(p => p.Value ?? 0m);
        var complete = priced.All(p => p.Value is not null);
        // Profit over the priced holdings only, so a missing price doesn't look like a loss.
        var pricedInvested = priced.Where(p => p.Value is not null).Sum(p => p.Holding.CostBasisEur);

        var views = priced.Select(p => new HoldingView(
            p.Holding.AssetSymbol,
            catalog.Find(p.Holding.AssetSymbol)?.Name ?? p.Holding.AssetSymbol,
            p.Holding.Units,
            p.Holding.CostBasisEur,
            p.Holding.AverageBuyPrice,
            p.Price,
            p.Value,
            p.Value - p.Holding.CostBasisEur,
            p.Value is { } v ? Percent(v - p.Holding.CostBasisEur, p.Holding.CostBasisEur) : null,
            p.Value is { } w ? Percent(w, value) : null)).ToList();

        var roundUpsInvested = await db.Orders
            .Where(o => o.UserId == userId && o.Source == OrderSource.RoundUp && o.Side == OrderSide.Buy)
            .SumAsync(o => o.AmountEur, cancellationToken);

        return new PortfolioView(invested, value, value - pricedInvested, Percent(value - pricedInvested, pricedInvested), complete, views,
            roundUpsInvested);
    }

    public async Task<IReadOnlyList<OrderView>> GetOrdersAsync(Guid userId, int take, CancellationToken cancellationToken = default)
    {
        ValidateTake(take);

        return await db.Orders.AsNoTracking()
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.ExecutedAt)
            .Take(take)
            .Select(o => new OrderView(o.Id, o.AssetSymbol, o.Side, o.AmountEur, o.PriceEur, o.Units, o.Source, o.SourceTransactionId, o.ExecutedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RoundUpView>> GetRoundUpsAsync(Guid userId, int take, CancellationToken cancellationToken = default)
    {
        ValidateTake(take);

        var receipts = await db.RoundUpReceipts.AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

        // What each invested round-up bought (one order per asset of the split), in one query for the whole page.
        var transactionIds = receipts.Select(r => (Guid?)r.TransactionId).ToList();
        var orders = (await db.Orders.AsNoTracking()
                .Where(o => o.UserId == userId && o.Source == OrderSource.RoundUp && transactionIds.Contains(o.SourceTransactionId))
                .ToListAsync(cancellationToken))
            .ToLookup(o => o.SourceTransactionId!.Value);

        return receipts
            .Select(r => new RoundUpView(r.TransactionId, r.RoundedAmountEur, r.AmountEur, r.Status, r.ReasonCode, r.CreatedAt,
                orders[r.TransactionId]
                    .OrderBy(o => o.AssetSymbol, StringComparer.Ordinal)
                    .Select(o => new RoundUpOrderView(o.AssetSymbol, o.Units, o.PriceEur, o.AmountEur))
                    .ToList()))
            .ToList();
    }

    public async Task<InvestmentStatement> GetStatementAsync(Guid userId, int? year, CancellationToken cancellationToken = default)
    {
        if (year is < InvestmentStatement.MinYear or > InvestmentStatement.MaxYear)
        {
            throw new InvestmentValidationException("year", $"Must be between {InvestmentStatement.MinYear} and {InvestmentStatement.MaxYear}.");
        }

        var orders = db.Orders.AsNoTracking().Where(o => o.UserId == userId);
        if (year is { } y)
        {
            var from = new DateTimeOffset(y, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var to = from.AddYears(1);
            orders = orders.Where(o => o.ExecutedAt >= from && o.ExecutedAt < to);
        }

        return InvestmentStatement.Create(year, await orders.OrderBy(o => o.ExecutedAt).ThenBy(o => o.Id).ToListAsync(cancellationToken));
    }

    public async Task<PerformanceView> GetPerformanceAsync(Guid userId, int days, CancellationToken cancellationToken = default)
    {
        if (days is < 1 or > MaxDays)
        {
            throw new InvestmentValidationException("days", $"Must be between 1 and {MaxDays}.");
        }

        var to = clock.Today;
        var from = to.AddDays(1 - days);
        var snapshots = await db.Snapshots.AsNoTracking()
            .Where(s => s.UserId == userId && s.Date >= from && s.Date <= to)
            .OrderBy(s => s.Date)
            .ToListAsync(cancellationToken);
        var points = snapshots
            .Select(s => new PerformancePointView(s.Date, s.ValueEur, s.InvestedEur, s.ProfitEur, Percent(s.ProfitEur, s.InvestedEur)))
            .ToList();

        if (snapshots.Count == 0)
        {
            return new PerformanceView(from, to, 0m, 0m, 0m, 0m, 0m, points);
        }

        // Money put in minus money taken out by sales meanwhile (ADR-I010): a sale's profit counts as gain.
        var (start, end) = (snapshots[0], snapshots[^1]);
        var netInvested = end.NetInvestedEur - start.NetInvestedEur;
        var gain = end.ValueEur - start.ValueEur - netInvested;
        // Relative to what was at work: money taken out doesn't shrink the base and inflate the percentage.
        var basis = start.ValueEur + Math.Max(netInvested, 0m);
        return new PerformanceView(from, to, start.ValueEur, end.ValueEur, netInvested, gain, Percent(gain, basis), points);
    }

    private async Task<PriceView?> PriceAsync(string symbol, CancellationToken cancellationToken)
    {
        try
        {
            var price = await prices.GetCurrentPriceAsync(symbol, cancellationToken);
            return new PriceView(price.PriceEur, price.AsOf, price.Source, price.IsStale);
        }
        catch (PriceUnavailableException)
        {
            return null;
        }
    }

    private List<AssetAllocation> Validate(UpdateRoundUpSettings request)
    {
        if (request.Multiplier is < RoundUpSettings.MinMultiplier or > RoundUpSettings.MaxMultiplier)
        {
            throw new InvestmentValidationException("multiplier",
                $"Must be between {RoundUpSettings.MinMultiplier} and {RoundUpSettings.MaxMultiplier}.");
        }

        if (request.Allocations is not { Count: > 0 and <= MaxAllocations })
        {
            throw new InvestmentValidationException("allocations", $"Give between 1 and {MaxAllocations} assets.");
        }

        var allocations = new List<AssetAllocation>();
        for (var i = 0; i < request.Allocations.Count; i++)
        {
            var item = request.Allocations[i];
            if (item is null || string.IsNullOrWhiteSpace(item.Asset) || catalog.Find(item.Asset) is null)
            {
                throw new InvestmentValidationException($"allocations[{i}].asset",
                    $"Unknown asset. Choose one of: {string.Join(", ", catalog.GetAll().Select(a => a.Symbol))}.");
            }

            if (item.Percent is <= 0 or > 100 || decimal.Round(item.Percent, 2) != item.Percent)
            {
                throw new InvestmentValidationException($"allocations[{i}].percent", "Must be above 0 and at most 100, with at most 2 decimals.");
            }

            allocations.Add(new AssetAllocation(item.Asset, item.Percent));
        }

        if (allocations.Select(a => a.AssetSymbol).Distinct().Count() != allocations.Count)
        {
            throw new InvestmentValidationException("allocations", "Each asset can appear only once.");
        }

        if (allocations.Sum(a => a.Percent) != 100m)
        {
            throw new InvestmentValidationException("allocations", "The percentages must add up to 100.");
        }

        return allocations;
    }

    private static void ValidateTake(int take)
    {
        if (take is < 1 or > MaxTake)
        {
            throw new InvestmentValidationException("take", $"Must be between 1 and {MaxTake}.");
        }
    }

    private static decimal Percent(decimal part, decimal whole) => whole == 0 ? 0m : Math.Round(part / whole * 100m, 2);

    private static RoundUpSettingsView ToView(RoundUpSettings settings) => new(
        settings.Enabled,
        settings.Multiplier,
        RoundUpSettings.MinMultiplier,
        RoundUpSettings.MaxMultiplier,
        settings.Allocations.Select(a => new AllocationView(a.AssetSymbol, a.Percent)).ToList());
}
