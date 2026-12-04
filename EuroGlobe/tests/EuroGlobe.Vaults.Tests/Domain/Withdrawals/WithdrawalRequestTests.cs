using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;

namespace EuroGlobe.Vaults.Tests.Domain.Withdrawals;

public sealed class WithdrawalRequestTests
{
    internal static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    internal static readonly TimeSpan Expiry = TimeSpan.FromHours(24);
    internal static readonly Guid Vault = Guid.NewGuid();
    internal static readonly Guid Jonas = Guid.NewGuid();
    internal const string RecipientIban = "LT12 7044 0001 2345 6789";

    internal static WithdrawalRequest NewRequest() =>
        WithdrawalRequest.Create(Vault, Jonas, 900m, "LT121000011101001000", " Nov 2026 rent ", Now, Expiry);

    [Fact]
    public void Create_IsPending_InitiatorCounted_ExpiresAfterTheWindow()
    {
        var request = NewRequest();

        Assert.NotEqual(Guid.Empty, request.Id);
        Assert.Equal((Vault, Jonas, 900m, "LT121000011101001000", "Nov 2026 rent", WithdrawalStatus.Pending),
            (request.VaultId, request.RequestedBy, request.Amount, request.ToIban, request.Reason, request.Status));
        Assert.Equal((Now, Now.AddHours(24), (DateTimeOffset?)null, (string?)null),
            (request.CreatedAt, request.ExpiresAt, request.DecidedAt, request.FailureReason));
        var vote = Assert.Single(request.Approvals);
        Assert.Equal((request.Id, Jonas, WithdrawalDecision.Approve, Now), (vote.RequestId, vote.UserId, vote.Decision, vote.At));
        Assert.Equal(1, request.ApprovalCount);
        Assert.True(request.HasVoted(Jonas));
    }

    [Fact]
    public void Create_NormalisesTheIban()
    {
        var request = WithdrawalRequest.Create(Vault, Jonas, 1m, "lt12 1000 0111 0100 1000", "x", Now, Expiry);

        Assert.Equal("LT121000011101001000", request.ToIban);
    }

    [Fact]
    public void Create_InvalidAmountIbanReason_ReportsEveryField()
    {
        var ex = Assert.Throws<VaultValidationException>(() =>
            WithdrawalRequest.Create(Vault, Jonas, 0.001m, "LT00 0000", new string('x', 141), Now, Expiry));

        Assert.Equal(new[] { "amount", "reason", "toIban" }, ex.Errors.Keys.Order());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Create_AmountNotPositive_Is400(decimal amount)
    {
        var ex = Assert.Throws<VaultValidationException>(() => WithdrawalRequest.Create(Vault, Jonas, amount, "LT121000011101001000", "rent", Now, Expiry));

        Assert.Equal(new[] { "amount" }, ex.Errors.Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Create_ReasonMissing_Is400(string? reason)
    {
        Assert.Throws<VaultValidationException>(() => WithdrawalRequest.Create(Vault, Jonas, 1m, "LT121000011101001000", reason, Now, Expiry));
    }

    [Fact]
    public void Create_UnknownVaultOrMember_OrNoExpiry_Throws()
    {
        Assert.Throws<ArgumentException>(() => WithdrawalRequest.Create(Guid.Empty, Jonas, 1m, "LT121000011101001000", "x", Now, Expiry));
        Assert.Throws<ArgumentException>(() => WithdrawalRequest.Create(Vault, Guid.Empty, 1m, "LT121000011101001000", "x", Now, Expiry));
        Assert.Throws<ArgumentOutOfRangeException>(() => WithdrawalRequest.Create(Vault, Jonas, 1m, "LT121000011101001000", "x", Now, TimeSpan.Zero));
    }

    [Fact]
    public void IsExpiredAt_FalseBefore_TrueExactlyAtAndAfter()
    {
        var request = NewRequest();

        Assert.False(request.IsExpiredAt(request.ExpiresAt.AddTicks(-1)));
        Assert.True(request.IsExpiredAt(request.ExpiresAt));
        Assert.True(request.IsExpiredAt(request.ExpiresAt.AddDays(1)));
    }

    [Fact]
    public void Fail_LongReason_IsCutToTheColumnLength()
    {
        var request = NewRequest();

        request.Fail(new string('x', 600), Now);

        Assert.Equal(WithdrawalRequest.MaxFailureReasonLength, request.FailureReason!.Length);
    }
}
