using System.Text.Json.Serialization;

namespace EuroGlobe.Vaults.Application.Withdrawals;

/// <summary>The approval chain's three links, in the order they run (spec Fig. 12, SCR-20).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChainStep>))]
public enum ChainStep
{
    Balance,
    Signatures,
    Payment,
}

internal static class ChainSteps
{
    // A failed run is stored as "<handler>: <reason>" (WithdrawalService), so requests that failed before this field
    // existed get it too (ADR-V005). Null for anything else, including a rejection by a member's vote.
    public static ChainStep? FailedStepOf(string? failureReason) =>
        failureReason is null ? null
        : StartsWith(failureReason, nameof(BalanceValidator)) ? ChainStep.Balance
        : StartsWith(failureReason, nameof(SignatureValidator)) ? ChainStep.Signatures
        : StartsWith(failureReason, nameof(ExecutePaymentHandler)) ? ChainStep.Payment
        : null;

    private static bool StartsWith(string reason, string handler) => reason.StartsWith(handler + ":", StringComparison.Ordinal);
}
