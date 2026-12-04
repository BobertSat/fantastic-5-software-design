namespace EuroGlobe.Leasing.Application;

internal sealed record CheckResult(bool Approved, string? Reason)
{
    public static CheckResult Pass() => new(true, null);

    public static CheckResult Fail(string reason) => new(false, reason);
}

internal sealed record ApprovalDecision(bool Approved, string? Reason);
