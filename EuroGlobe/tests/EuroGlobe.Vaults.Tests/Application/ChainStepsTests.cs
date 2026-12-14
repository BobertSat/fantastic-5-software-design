using EuroGlobe.Vaults.Application.Withdrawals;

namespace EuroGlobe.Vaults.Tests.Application;

public sealed class ChainStepsTests
{
    [Theory]
    [InlineData("BalanceValidator: Insufficient reserved funds: 900.00 needed, 0.00 reserved.", ChainStep.Balance)]
    [InlineData("SignatureValidator: 1 of 2 required approvals from active members.", ChainStep.Signatures)]
    [InlineData("ExecutePaymentHandler: The payment was refused: no.", ChainStep.Payment)]
    public void FailedStepOf_EachHandlersReason_NamesItsStep(string reason, ChainStep step)
    {
        Assert.Equal(step, ChainSteps.FailedStepOf(reason));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("BalanceValidator")]
    [InlineData("Something else: BalanceValidator: no")]
    public void FailedStepOf_NoOrUnknownReason_IsNull(string? reason)
    {
        Assert.Null(ChainSteps.FailedStepOf(reason));
    }
}
