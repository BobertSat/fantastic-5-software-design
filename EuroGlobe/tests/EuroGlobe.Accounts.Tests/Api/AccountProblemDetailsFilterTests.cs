using EuroGlobe.Api.Controllers.Accounts;
using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Accounts.Tests.Api;

public class AccountProblemDetailsFilterTests
{
    [Theory]
    [InlineData(AccountOperationException.ValidationFailed, 400)]
    [InlineData(AccountOperationException.GroupAccountDebit, 403)]
    [InlineData(AccountOperationException.TransferForbidden, 403)]
    [InlineData(AccountOperationException.AccountNotFound, 404)]
    [InlineData(AccountOperationException.AccountNotActive, 409)]
    [InlineData(AccountOperationException.ConcurrentUpdate, 409)]
    [InlineData(AccountOperationException.InsufficientFunds, 422)]
    [InlineData(AccountOperationException.KycNotVerified, 422)]
    [InlineData(AccountOperationException.CurrencyMismatch, 422)]
    [InlineData(AccountOperationException.TransferRejected, 422)]
    public void EveryCode_HasItsStatus(string code, int status)
        => Assert.Equal(status, AccountProblemDetailsFilter.StatusFor(code));
}
