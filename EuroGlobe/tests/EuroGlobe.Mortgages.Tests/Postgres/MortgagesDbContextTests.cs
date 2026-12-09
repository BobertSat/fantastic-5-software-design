using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EuroGlobe.Mortgages.Tests.Postgres;

[Collection(PostgresCollection.Name)]
public sealed class MortgagesDbContextTests(PostgresFixture postgres) : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 10, 0, 0, TimeSpan.Zero);
    private readonly List<ServiceProvider> _providers = [];

    private async Task<Func<MortgagesDbContext>> NewDatabaseAsync()
    {
        var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", await postgres.CreateDatabaseAsync()));
        _providers.Add(provider);
        return () => provider.CreateScope().ServiceProvider.GetRequiredService<MortgagesDbContext>();
    }

    /// <summary>A Delinquent mortgage with every column filled, reached through the real lifecycle.</summary>
    private static Mortgage FullMortgage()
    {
        var mortgage = Mortgage.Submit(
            Guid.NewGuid(),
            new MortgageApplicationData(Guid.NewGuid(), 250_000m, 50_000m, 200_000m, 300, MortgagePurpose.BuyToLet,
                4_800m, 250m, "docs/bank_statement.pdf", CreditCheckConsent: true),
            new StateChange(Now.AddMonths(-5), "user:test"));
        mortgage.Approve(new StateChange(Now.AddMonths(-5).AddMinutes(1), StateChange.SystemActor, "Scoring passed"));
        mortgage.SelectRate(new RateSelection(RateType.Variable, 0.0415m, 0.014m, 1_072.32m), Now.AddMonths(-5));
        mortgage.Sign(new StateChange(Now.AddMonths(-4), "user:test"));
        mortgage.MarkOverdue(new DateOnly(2026, 11, 28), new StateChange(Now, StateChange.SystemActor, "Installment 4 overdue"));

        mortgage.CreditScore = 785;
        mortgage.LtvRatio = 0.8m;
        mortgage.DtiRatio = 0.275521m;
        mortgage.StressDtiRatio = 0.312345m;
        mortgage.ScoringReport = new ScoringReport
        {
            Rules =
            [
                new ScoringRuleResult { Name = "LTV", Value = 0.8m, Limit = 0.85m, Passed = true },
                new ScoringRuleResult { Name = "StressTest", Value = 0.312345m, Limit = 0.35m, Passed = true, Informational = true },
            ],
        };
        mortgage.RejectionReasons = ["first reason", "second reason"];
        mortgage.RemainingPrincipal = 198_420.55m;
        mortgage.RemainingTermMonths = 296;
        mortgage.NextDueDate = new DateOnly(2026, 12, 28);
        mortgage.IsSubscribedToEuribor = true;
        mortgage.DisbursedAt = Now.AddMonths(-4);
        return mortgage;
    }

    [Fact]
    public async Task Migration_FreshDatabase_CreatesMortgagesSchemaTablesAndOwnHistory()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'mortgages' ORDER BY table_name", connection);
        var tables = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        Assert.Equal(
            ["__EFMigrationsHistory", "euribor_rates", "mortgage_early_repayments", "mortgage_installments", "mortgage_rate_changes", "mortgage_state_transitions", "mortgages"],
            tables);
    }

    [Theory]
    [InlineData("mortgages", "principal_amount", "numeric", 19, 2)]
    [InlineData("mortgages", "annual_rate", "numeric", 9, 6)]
    [InlineData("mortgages", "dti_ratio", "numeric", 9, 6)]
    [InlineData("mortgage_installments", "amount", "numeric", 19, 2)]
    [InlineData("euribor_rates", "rate", "numeric", 9, 6)]
    public async Task Migration_MoneyAndRateColumns_HaveAgreedPrecision(string table, string column, string type, int precision, int scale)
    {
        await using var connection = new NpgsqlConnection(await postgres.CreateDatabaseAsync());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT data_type, numeric_precision, numeric_scale FROM information_schema.columns " +
            "WHERE table_schema = 'mortgages' AND table_name = @t AND column_name = @c", connection);
        command.Parameters.AddWithValue("t", table);
        command.Parameters.AddWithValue("c", column);
        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal((type, precision, scale), (reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2)));
    }

    [Fact]
    public async Task SaveAndLoad_FullMortgage_RoundTripsEveryColumn()
    {
        var newContext = await NewDatabaseAsync();
        var mortgage = FullMortgage();
        mortgage.Installments.Add(new Installment
        {
            Seq = 1, DueDate = new DateOnly(2026, 8, 28), PrincipalPart = 380.15m, InterestPart = 692.17m, Amount = 1_072.32m,
            Status = InstallmentStatus.Paid, PaidAt = Now.AddMonths(-3), PaidAmount = 1_072.32m,
        });
        mortgage.Installments.Add(new Installment
        {
            Seq = 2, DueDate = new DateOnly(2026, 9, 28), PrincipalPart = 381.46m, InterestPart = 690.86m, Amount = 1_072.32m,
            Status = InstallmentStatus.Overdue,
        });
        mortgage.RateChanges.Add(new RateChange
        {
            OldEuribor = 0.0275m, NewEuribor = 0.03m, OldRate = 0.0415m, NewRate = 0.044m, OldPayment = 1_072.32m, NewPayment = 1_100.01m, At = Now,
        });

        await using (var db = newContext())
        {
            db.Mortgages.Add(mortgage);
            db.EuriborRates.Add(new EuriborRate { Rate = 0.0275m, EffectiveAt = Now, SetBy = "seed" });
            await db.SaveChangesAsync();
        }

        await using var read = newContext();
        var loaded = await read.Mortgages
            .Include(m => m.Installments)
            .Include(m => m.StateTransitions)
            .Include(m => m.RateChanges)
            .SingleAsync(m => m.Id == mortgage.Id);

        Assert.Equal(
            (mortgage.UserId, mortgage.AccountId, 250_000m, 50_000m, 200_000m, 300, MortgagePurpose.BuyToLet),
            (loaded.UserId, loaded.AccountId, loaded.PropertyValue, loaded.DownPayment, loaded.PrincipalAmount, loaded.TermMonths, loaded.Purpose));
        Assert.Equal((4_800m, 250m, "docs/bank_statement.pdf", true), (loaded.NetMonthlyIncome, loaded.ExistingMonthlyDebt, loaded.IncomeProofDocumentRef, loaded.CreditCheckConsent));
        Assert.Equal((785, 0.8m, 0.275521m, 0.312345m), (loaded.CreditScore, loaded.LtvRatio, loaded.DtiRatio, loaded.StressDtiRatio));
        Assert.Equal(["first reason", "second reason"], loaded.RejectionReasons);
        Assert.Equal((MortgageState.Delinquent, RateType.Variable, 0.0415m, 0.014m, 1_072.32m), (loaded.State, loaded.RateType, loaded.AnnualRate, loaded.Margin, loaded.MonthlyPayment));
        Assert.Equal((198_420.55m, 296, new DateOnly(2026, 12, 28), true), (loaded.RemainingPrincipal, loaded.RemainingTermMonths, loaded.NextDueDate, loaded.IsSubscribedToEuribor));
        Assert.Equal((mortgage.SignedAt, mortgage.DisbursedAt, new DateOnly(2026, 11, 28)), (loaded.SignedAt, loaded.DisbursedAt, loaded.DelinquentSince));
        Assert.Null(loaded.ClosedAt);
        Assert.Null(loaded.ClosureReason);
        Assert.Equal((mortgage.CreatedAt, mortgage.UpdatedAt), (loaded.CreatedAt, loaded.UpdatedAt));
        Assert.NotEqual(0u, loaded.Version);

        var report = Assert.IsType<ScoringReport>(loaded.ScoringReport);
        Assert.Equal(["LTV", "StressTest"], report.Rules.Select(r => r.Name));
        Assert.True(report.Rules[1].Informational);
        Assert.Equal(0.312345m, report.Rules[1].Value);

        Assert.Equal([1, 2], loaded.Installments.OrderBy(i => i.Seq).Select(i => i.Seq));
        var paid = loaded.Installments.Single(i => i.Seq == 1);
        Assert.Equal((InstallmentStatus.Paid, 1_072.32m, new DateOnly(2026, 8, 28)), (paid.Status, paid.PaidAmount, paid.DueDate));
        Assert.Null(loaded.Installments.Single(i => i.Seq == 2).PaidAt);

        Assert.Equal(
            [(null, MortgageState.UnderReview), (MortgageState.UnderReview, MortgageState.Approved), (MortgageState.Approved, MortgageState.Active), (MortgageState.Active, MortgageState.Delinquent)],
            loaded.StateTransitions.OrderBy(t => t.At).Select(t => ((MortgageState?)t.FromState, t.ToState)));
        Assert.Contains(loaded.StateTransitions, t => t.ToState == MortgageState.Delinquent && t.Reason == "Installment 4 overdue" && t.Actor == "system");
        var change = Assert.Single(loaded.RateChanges);
        Assert.Equal((0.03m, 0.044m, 1_100.01m), (change.NewEuribor, change.NewRate, change.NewPayment));
        Assert.Equal(0.0275m, (await read.EuriborRates.SingleAsync()).Rate);
    }

    [Fact]
    public async Task Save_MoneyWithMoreThanTwoDecimals_IsRoundedByTheColumn()
    {
        var newContext = await NewDatabaseAsync();
        var mortgage = FullMortgage();
        mortgage.RemainingPrincipal = 100.005m;
        mortgage.AnnualRate = 0.04150049m;
        await using (var db = newContext())
        {
            db.Mortgages.Add(mortgage);
            await db.SaveChangesAsync();
        }

        await using var read = newContext();
        var loaded = await read.Mortgages.SingleAsync();

        Assert.Equal(100.01m, loaded.RemainingPrincipal);
        Assert.Equal(0.041500m, loaded.AnnualRate);
    }

    [Fact]
    public async Task Save_TransitionsInOneRequest_GetSequenceInTheOrderTheyHappened()
    {
        var newContext = await NewDatabaseAsync();
        var mortgage = FullMortgage();
        await using (var db = newContext())
        {
            db.Mortgages.Add(mortgage);
            await db.SaveChangesAsync();
        }

        await using var read = newContext();
        var loaded = await read.Mortgages.Include(m => m.StateTransitions).SingleAsync();

        Assert.Equal(4, loaded.LastTransitionSequence);
        Assert.Equal(
            [MortgageState.UnderReview, MortgageState.Approved, MortgageState.Active, MortgageState.Delinquent],
            loaded.StateTransitions.OrderBy(t => t.Sequence).Select(t => t.ToState));
    }

    [Fact]
    public async Task Migration_AddTransitionSequence_NumbersExistingTransitionsPerMortgage()
    {
        var connectionString = await postgres.CreateDatabaseAsync(migrate: false);
        await using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MortgagesDbContext>();
            await db.GetInfrastructure().GetRequiredService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>()
                .MigrateAsync("20261128122148_InitialCreate");
            await db.Database.ExecuteSqlRawAsync(@"
                INSERT INTO mortgages.mortgages (id, user_id, account_id, property_value, down_payment, principal_amount, term_months, purpose,
                    net_monthly_income, existing_monthly_debt, income_proof_document_ref, credit_check_consent, rejection_reasons, state,
                    remaining_principal, remaining_term_months, is_subscribed_to_euribor, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-0000000000a1', gen_random_uuid(), gen_random_uuid(), 250000, 50000, 200000, 300, 'Primary',
                    4800, 250, 'doc', true, ARRAY[]::text[], 'Approved', 200000, 300, false, now(), now());
                INSERT INTO mortgages.mortgage_state_transitions (id, mortgage_id, from_state, to_state, at, actor) VALUES
                    ('00000000-0000-0000-0000-0000000000f2', '00000000-0000-0000-0000-0000000000a1', 'UnderReview', 'Approved', '2026-11-30T09:00:00Z', 'system'),
                    ('00000000-0000-0000-0000-0000000000f1', '00000000-0000-0000-0000-0000000000a1', NULL, 'UnderReview', '2026-11-30T09:00:00Z', 'user:x');");

            await db.Database.MigrateAsync();
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT sequence, to_state FROM mortgages.mortgage_state_transitions ORDER BY sequence", connection);
        var rows = new List<(int, string)>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                rows.Add((reader.GetInt32(0), reader.GetString(1)));
            }
        }

        // Equal timestamps: ties are broken by id, so the backfill is deterministic.
        Assert.Equal([(1, "UnderReview"), (2, "Approved")], rows);
        await using var last = new NpgsqlCommand("SELECT last_transition_sequence FROM mortgages.mortgages", connection);
        Assert.Equal(2, (int)(await last.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Save_ConcurrentUpdateOfSameMortgage_SecondWriterIsRejected()
    {
        var newContext = await NewDatabaseAsync();
        var mortgage = FullMortgage();
        await using (var db = newContext())
        {
            db.Mortgages.Add(mortgage);
            await db.SaveChangesAsync();
        }

        await using var first = newContext();
        await using var second = newContext();
        var a = await first.Mortgages.SingleAsync();
        var b = await second.Mortgages.SingleAsync();
        a.Regularize(new StateChange(Now, StateChange.SystemActor));
        await first.SaveChangesAsync();
        b.Terminate(new StateChange(Now, StateChange.AdminActor));

        // Either guard can fire first: xmin (DbUpdateConcurrencyException) or the unique transition number
        // (DbUpdateException). Both reject the second writer; the first writer's change is kept.
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => second.SaveChangesAsync());
        await using var check = newContext();
        var stored = await check.Mortgages.Include(m => m.StateTransitions).SingleAsync();
        Assert.Equal(MortgageState.Active, stored.State);
        Assert.Equal(5, stored.StateTransitions.Count);
    }

    [Fact]
    public async Task SaveOrConflict_LostRaceOnRow_ThrowsMortgageConcurrency()
    {
        var newContext = await NewDatabaseAsync();
        await using (var db = newContext())
        {
            db.Mortgages.Add(FullMortgage());
            await db.SaveChangesAsync();
        }

        await using var first = newContext();
        await using var second = newContext();
        var a = await first.Mortgages.SingleAsync();
        var b = await second.Mortgages.SingleAsync();
        a.RemainingPrincipal = 1m;
        await first.SaveOrConflictAsync(CancellationToken.None);
        b.RemainingPrincipal = 2m;

        await Assert.ThrowsAsync<MortgageConcurrencyException>(() => second.SaveOrConflictAsync(CancellationToken.None));
    }

    [Fact]
    public async Task SaveOrConflict_BothAddTheNextTransition_ThrowsMortgageConcurrency()
    {
        var newContext = await NewDatabaseAsync();
        await using (var db = newContext())
        {
            db.Mortgages.Add(FullMortgage());
            await db.SaveChangesAsync();
        }

        await using var first = newContext();
        await using var second = newContext();
        var a = await first.Mortgages.SingleAsync();
        var b = await second.Mortgages.SingleAsync();
        a.Regularize(new StateChange(Now, StateChange.SystemActor));
        await first.SaveOrConflictAsync(CancellationToken.None);
        b.Terminate(new StateChange(Now, StateChange.AdminActor));

        await Assert.ThrowsAsync<MortgageConcurrencyException>(() => second.SaveOrConflictAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Delete_Mortgage_CascadesToItsChildRows()
    {
        var newContext = await NewDatabaseAsync();
        var mortgage = FullMortgage();
        mortgage.Installments.Add(new Installment { Seq = 1, DueDate = new DateOnly(2026, 12, 1), Amount = 1m });
        await using (var db = newContext())
        {
            db.Mortgages.Add(mortgage);
            await db.SaveChangesAsync();
            db.Mortgages.Remove(mortgage);
            await db.SaveChangesAsync();
        }

        await using var read = newContext();
        Assert.Equal(0, await read.Installments.CountAsync());
    }

    public void Dispose()
    {
        foreach (var provider in _providers)
        {
            provider.Dispose();
        }
    }
}
