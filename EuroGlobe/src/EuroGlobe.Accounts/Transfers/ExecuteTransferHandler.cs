using System.Globalization;
using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Repositories;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;

namespace EuroGlobe.Accounts.Transfers;

public sealed class ExecuteTransferHandler(
    IAccountRepository accounts,
    ITransactionRepository ledger,
    IAuditLog audit,
    ISepaGateway sepa,
    IClock clock) : TransferHandler
{
    private readonly IAccountRepository _accounts = accounts;
    private readonly ITransactionRepository _ledger = ledger;
    private readonly IAuditLog _audit = audit;
    private readonly ISepaGateway _sepa = sepa;
    private readonly IClock _clock = clock;

    public override async Task HandleAsync(TransferContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (context.FromReserved)
        {
            context.From.DebitReserved(context.Amount);
        }
        else
        {
            context.From.Debit(context.Amount);
        }

        try
        {
            if (context.To is not null)
            {
                context.To.Credit(context.Amount);
            }
            else
            {
                var sent = await _sepa.SendAsync(context.From.Iban, context.ToIban, context.Amount, context.Currency, cancellationToken);
                if (!sent)
                {
                    throw new TransferException(TransferFailure.Unprocessable,
                        "SEPA gateway rejected the transfer.");
                }
            }
        }
        catch
        {
            // Best-effort compensation on source account if downstream step fails
            try
            {
                context.From.Credit(context.Amount);
                if (context.FromReserved)
                {
                    context.From.Reserve(context.Amount);
                }
            }
            catch
            {
                // Avoid masking the original exception during rollback
            }

            throw;
        }

        await _ledger.AddAsync(
            new Transaction(context.From.Id, TransactionType.Transfer, -context.Amount, context.Currency,
                $"Transfer to {context.ToIban}", _clock, context.ToIban, context.TransferId),
            cancellationToken);

        if (context.To is not null)
        {
            await _ledger.AddAsync(
                new Transaction(context.To.Id, TransactionType.Transfer, context.Amount, context.Currency,
                    $"Transfer from {context.From.Iban}", _clock, context.From.Iban, context.TransferId),
                cancellationToken);
        }

        // Saves both balances and both ledger entries together.
        await _accounts.UpdateAsync(context.From, cancellationToken);
        if (context.To is not null)
        {
            await _accounts.UpdateAsync(context.To, cancellationToken);
        }

        var formattedAmount = context.Amount.ToString("0.00", CultureInfo.InvariantCulture);

        await _audit.LogAsync(
            context.From.OwnerId,
            "TRANSFER_SENT",
            "Account",
            context.From.Id.ToString(),
            $"{formattedAmount} {context.Currency} to {context.ToIban} (transfer {context.TransferId}, {(context.IsExternal ? "external" : "internal")}{(context.FromReserved ? ", reserved payout approved outside Accounts, no owner SCA" : "")})",
            cancellationToken);

        if (context.To is not null)
        {
            await _audit.LogAsync(
                context.To.OwnerId,
                "TRANSFER_RECEIVED",
                "Account",
                context.To.Id.ToString(),
                $"{formattedAmount} {context.Currency} from {context.From.Iban} (transfer {context.TransferId})",
                cancellationToken);
        }
    }
}