using System.Text.Json.Serialization;

namespace EuroGlobe.Vaults.Domain.Withdrawals;

[JsonConverter(typeof(JsonStringEnumConverter<WithdrawalStatus>))]
public enum WithdrawalStatus
{
    Pending,
    Executed,
    Rejected,
    Expired,
}

[JsonConverter(typeof(JsonStringEnumConverter<WithdrawalDecision>))]
public enum WithdrawalDecision
{
    Approve,
    Reject,
}
