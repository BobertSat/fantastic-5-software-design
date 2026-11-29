using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Application;

internal static class LeasingPayments
{
    // The contract id goes in as the ledger reference, so every charge can be traced back to its contract (ADR-L005).
    public static Task DebitAsync(IAccountService accounts, LeasingContract contract, int paymentNumber, CancellationToken cancellationToken) =>
        accounts.DebitAsync(
            contract.AccountId,
            [new LedgerLine(contract.MonthlyFee, LedgerEntryType.Withdrawal, $"Leasing {contract.Id} payment {paymentNumber}")],
            contract.Id,
            cancellationToken);
}
