using EuroGlobe.Leasing.Application;

namespace EuroGlobe.Leasing.Tests.Application;

public sealed class ApprovalChecksTests
{
    [Theory]
    [InlineData(LeasingFacade.InsufficientBalanceReason, ApprovalCheck.Balance)]
    [InlineData(MockInsuranceService.DeclinedReason, ApprovalCheck.Insurance)]
    [InlineData(MockDealerService.UnavailableReason, ApprovalCheck.Dealer)]
    public void FailedCheckOf_EachFacadeReason_NamesItsCheck(string reason, ApprovalCheck check)
    {
        Assert.Equal(check, ApprovalChecks.FailedCheckOf(reason));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Another insurer said no")]
    public void FailedCheckOf_NoOrUnknownReason_IsNull(string? reason)
    {
        Assert.Null(ApprovalChecks.FailedCheckOf(reason));
    }
}
