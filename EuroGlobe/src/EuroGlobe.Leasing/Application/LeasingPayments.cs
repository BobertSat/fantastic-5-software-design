using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Application;

internal static class LeasingPayments
{
    // The contract id goes in as the ledger reference, so every charge can be traced back to its contract (ADR-L005).
    public static Task DebitAsync(IAccountService accounts, LeasingContract contract, int paymentNumber, CancellationToken cancellationToken) =>
        accounts.DebitAsync(contract.AccountId, [PaymentLine(contract, paymentNumber)], contract.Id, cancellationToken);

    // At approval the down payment and payment 1 are taken in one all-or-nothing debit (ADR-L004).
    public static Task DebitFirstPaymentAsync(IAccountService accounts, LeasingContract contract, CancellationToken cancellationToken)
    {
        var lines = new List<LedgerLine>(2);

        // The accounts module refuses a line of 0, and a lease without a down payment is allowed.
        if (contract.DownPayment > 0)
        {
            lines.Add(new LedgerLine(contract.DownPayment, LedgerEntryType.Withdrawal, $"Leasing {contract.Id} down payment"));
        }

        lines.Add(PaymentLine(contract, 1));
        return accounts.DebitAsync(contract.AccountId, lines, contract.Id, cancellationToken);
    }

    private static LedgerLine PaymentLine(LeasingContract contract, int paymentNumber) =>
        new(contract.MonthlyFee, LedgerEntryType.Withdrawal, $"Leasing {contract.Id} payment {paymentNumber}");
}
