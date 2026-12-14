namespace EuroGlobe.Leasing.Application;

/// <summary>The facade's three checks, in the order it runs them (spec Fig. 10, SCR-13).</summary>
public enum ApprovalCheck
{
    Balance,
    Insurance,
    Dealer,
}

internal static class ApprovalChecks
{
    // Worked out from the stored reason, so contracts rejected before this field existed get it too (ADR-L004).
    // A reason we don't recognise (e.g. from another insurer implementation) gives null; the reason text still says why.
    public static ApprovalCheck? FailedCheckOf(string? rejectionReason) => rejectionReason switch
    {
        LeasingFacade.InsufficientBalanceReason => ApprovalCheck.Balance,
        MockInsuranceService.DeclinedReason => ApprovalCheck.Insurance,
        MockDealerService.UnavailableReason => ApprovalCheck.Dealer,
        _ => null,
    };
}
