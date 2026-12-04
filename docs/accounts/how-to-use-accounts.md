# How to use Accounts from your module

Accounts (owner: member 2) holds the money. Other modules move money only through `IAccountService` in `EuroGlobe.Contracts` and must not reference `EuroGlobe.Accounts`. The design reasons are in [ADR-A001](../decisions/ADR-A001-account-errors.md) to [ADR-A005](../decisions/ADR-A005-composite-and-vault-accounts.md) and [ADR-P001](../decisions/ADR-P001-card-payments.md).

## 1. Pick the method

| You want to | Call |
|---|---|
| Charge a customer (loan, lease, fee) | `DebitAsync(accountId, amount, description)` |
| Charge several things at once, all or nothing | `DebitAsync(accountId, lines, reference)` with one `LedgerLine` per ledger entry |
| Pay money in (payout, refund) | `CreditAsync(accountId, amount, description)` |
| Hold money for later (vault withdrawal) | `ReserveAsync`, then `ReleaseAsync` if it is not used |
| Pay out held money that was approved elsewhere (vault signers) | `TransferReservedAsync(fromAccountId, toIban, amount, reference)` |
| Open a shared account (vault) | `OpenGroupAccountAsync(ownerId, currency)` |
| Show a user's accounts | `GetAccountsAsync(userId)` |

```csharp
await accounts.DebitAsync(contract.AccountId,
[
    new LedgerLine(150.00m, LedgerEntryType.Withdrawal, "Lease payment 3/36"),
    new LedgerLine(12.50m, LedgerEntryType.Withdrawal, "Insurance"),
], reference: paymentId, cancellationToken);
```

Rules:
- Amounts are positive, with at most 2 decimals. The method decides debit or credit.
- `GetAvailableBalanceAsync` is the balance minus reserved money; spending checks use it.
- `TransferReservedAsync` with a reference already used pays nothing and returns the same transfer id, so a retried job does not pay twice.
- A group (vault) account cannot be debited or transferred from directly, only through `TransferReservedAsync`.
- Transfers outside EuroGlobe (SEPA) are EUR only. Accounts can be EUR, USD or GBP.

## 2. Handle errors

Every error thrown on purpose is an `AccountOperationException` with a stable `Code`:

```csharp
try
{
    await accounts.DebitAsync(accountId, amount, "Lease payment", cancellationToken);
}
catch (AccountOperationException ex) when (ex.Code == AccountOperationException.InsufficientFunds)
{
    // mark the payment as missed
}
```

Codes: `VALIDATION_FAILED`, `ACCOUNT_NOT_FOUND`, `ACCOUNT_NOT_ACTIVE`, `CONCURRENT_UPDATE` (try again), `INSUFFICIENT_FUNDS`, `KYC_NOT_VERIFIED`, `CURRENCY_MISMATCH`, `GROUP_ACCOUNT_DEBIT`, `TRANSFER_FORBIDDEN`, `TRANSFER_REJECTED`. If one reaches a controller, it becomes problem+json with that `code` and the HTTP status from ADR-A001.

## 3. Card payments and round-up

Card payments go through `ICardPaymentService` (Payments). It charges only the purchase and publishes `PaymentCompleted` with `RoundedAmount` (EUR only). Investments charges the round-up itself; use `TransactionId` to skip duplicates.

## 4. Run it locally

```sh
docker run -d --name euroglobe-pg -e POSTGRES_PASSWORD=dev -p 5432:5432 postgres:17
export ConnectionStrings__EuroGlobe="Host=localhost;Database=euroglobe;Username=postgres;Password=dev"
# from EuroGlobe/, once per module DbContext: Jobs, Mortgages, Leasing, Identity (+ AuditDbContext), Accounts
dotnet ef database update --project src/EuroGlobe.Accounts --startup-project src/EuroGlobe.Api --context AccountsDbContext
Demo__EnableAdminEndpoints=true dotnet run --project src/EuroGlobe.Api --launch-profile http
```

Without the connection string, Accounts uses in-memory storage, so the data is lost on restart. Then follow `src/EuroGlobe.Api/Identity.http` (register, log in, 2FA) and `src/EuroGlobe.Api/Accounts.http` (accounts, deposit, transfer, card payment).
