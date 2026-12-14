using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Payments.Transactions;

namespace EuroGlobe.Payments.Services;

public sealed record CardPaymentResult(
    bool Success,
    Guid? TransactionId,
    decimal Amount,
    decimal RoundUpAmount,
    decimal TotalCharged,
    string Currency,
    string? FailureReason = null,
    string? FailureCode = null)
{
    public const string CardNotYours = "CARD_NOT_YOURS";
    public const string PaymentFailed = "PAYMENT_FAILED";

    public static CardPaymentResult Failed(string code, string reason, decimal amount = 0, string currency = "")
        => new(false, null, amount, 0, 0, currency, reason, code);
}

public interface ICardPaymentService
{
    // payerId: when given, the card must belong to this user.
    Task<CardPaymentResult> ProcessAsync(Guid cardId, decimal amount, string currency, string merchant,
        Guid? payerId = null, CancellationToken cancellationToken = default);
}

public sealed class CardPaymentService(ICardService cards, IAccountService accounts, IEventBus events) : ICardPaymentService
{
    private readonly ICardService _cards = cards;
    private readonly IAccountService _accounts = accounts;
    private readonly IEventBus _events = events;

    public async Task<CardPaymentResult> ProcessAsync(Guid cardId, decimal amount, string currency, string merchant,
        Guid? payerId = null, CancellationToken cancellationToken = default)
    {
        ITransaction transaction;
        try
        {
            transaction = new BaseTransaction(amount, currency, $"Card payment: {merchant}");
        }
        catch (ArgumentException ex)
        {
            return CardPaymentResult.Failed(AccountOperationException.ValidationFailed, ex.Message, amount, currency);
        }

        // Only the purchase is charged; Investments charges the round-up itself (ADR-I001). Round-ups are EUR only (ADR-A003).
        var roundUp = transaction.Currency == "EUR" ? new RoundUpDecorator(transaction).RoundUpAmount : 0m;

        var validation = await _cards.ValidateForPaymentAsync(cardId, transaction.Amount, cancellationToken);
        if (!validation.IsValid)
        {
            var reason = validation.FailureReason ?? "Card validation failed.";
            return CardPaymentResult.Failed(reason, reason, amount, transaction.Currency);
        }

        if (payerId is { } payer && validation.UserId != payer)
        {
            await _cards.ReleaseAsync(cardId, transaction.Amount, cancellationToken);
            return CardPaymentResult.Failed(CardPaymentResult.CardNotYours, "This card belongs to another customer.", amount, transaction.Currency);
        }

        var transactionId = Guid.NewGuid();

        try
        {
            await _accounts.DebitAsync(validation.AccountId,
                [new LedgerLine(transaction.Amount, LedgerEntryType.CardPayment, transaction.Description)], transactionId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The card check reserved the amount against today's limit; the payment didn't happen, so give it back.
            await _cards.ReleaseAsync(cardId, transaction.Amount, CancellationToken.None);
            var code = ex is AccountOperationException failure ? failure.Code : CardPaymentResult.PaymentFailed;
            return CardPaymentResult.Failed(code, ex.Message, amount, transaction.Currency);
        }

        try
        {
            await _events.PublishAsync(new PaymentCompleted(transactionId, validation.UserId, transaction.Amount, roundUp, transaction.Currency, validation.AccountId));
        }
        catch (Exception)
        {
            // Money is already moved; the investment side must never break the payment.
        }

        return new CardPaymentResult(true, transactionId, transaction.Amount, roundUp, transaction.Amount, transaction.Currency);
    }
}
