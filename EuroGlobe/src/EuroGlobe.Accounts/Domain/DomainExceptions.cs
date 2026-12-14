using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Accounts.Domain;

public abstract class DomainException(string code, string message) : AccountOperationException(code, message)
{
}

public sealed class AccountValidationException(string message) : DomainException(ValidationFailed, message)
{
}

public sealed class InsufficientFundsException(decimal requested, decimal available) : DomainException(InsufficientFunds, FormattableString.Invariant($"Insufficient funds: requested {requested:0.00}, available {available:0.00}."))
{
}

public sealed class AccountNotActiveException(Guid accountId, AccountStatus status) : DomainException(AccountNotActive, $"Account {accountId} is {status} and cannot be used for this operation.")
{
}

public sealed class CurrencyMismatchException(string expected, string actual) : DomainException(CurrencyMismatch, $"Currency mismatch: expected {expected}, got {actual}.")
{
}

public sealed class AccountNotFoundException(Guid accountId) : DomainException(AccountNotFound, $"Account {accountId} was not found.")
{
}

public sealed class AccountConcurrencyException(Guid accountId) : DomainException(ConcurrentUpdate, $"Account {accountId} was changed at the same time; please try again.")
{
}

public sealed class GroupAccountDebitException(Guid accountId) : DomainException(GroupAccountDebit, $"Account {accountId} is a group account; money leaves it only through an approved withdrawal.")
{
}
