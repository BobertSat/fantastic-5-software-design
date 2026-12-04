using EuroGlobe.Api.Controllers.Vaults;
using EuroGlobe.Vaults.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Vaults.Tests.Api;

public sealed class ProblemDetailsMappingTests
{
    private static DefaultHttpContext Http()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMvcCore();
        return new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
    }

    private static ExceptionContext Run(Exception exception)
    {
        var context = new ExceptionContext(new ActionContext(Http(), new RouteData(), new ActionDescriptor()), [])
        {
            Exception = exception,
        };
        new VaultProblemDetailsAttribute().OnException(context);
        return context;
    }

    public static TheoryData<VaultException, int, string> Errors => new()
    {
        { new VaultUnauthenticatedException(), 401, "UNAUTHENTICATED" },
        { new VaultForbiddenException(VaultErrorCodes.NotVaultAdmin, "Only the admin."), 403, "NOT_VAULT_ADMIN" },
        { VaultNotFoundException.Vault(Guid.Empty), 404, "VAULT_NOT_FOUND" },
        { new VaultConflictException(VaultErrorCodes.InvalidVaultState, "Active."), 409, "INVALID_VAULT_STATE" },
        { new VaultRuleViolationException(VaultErrorCodes.NotEnoughMembers, "Two members."), 422, "NOT_ENOUGH_MEMBERS" },
    };

    [Theory]
    [MemberData(nameof(Errors))]
    public void OnException_VaultError_ReturnsProblemWithStatusAndCode(VaultException error, int status, string code)
    {
        var context = Run(error);

        Assert.True(context.ExceptionHandled);
        var result = Assert.IsType<ObjectResult>(context.Result);
        var problem = Assert.IsAssignableFrom<ProblemDetails>(result.Value);
        Assert.Equal((status, (int?)status, code, error.Message), (result.StatusCode!.Value, problem.Status, problem.Extensions["code"], problem.Detail));
        Assert.False(string.IsNullOrEmpty(problem.Title));
    }

    [Fact]
    public void OnException_Validation_Returns400WithFieldErrors()
    {
        var error = new VaultValidationException(new Dictionary<string, string[]>
        {
            ["name"] = ["Must be 1 to 100 characters."],
            ["members"] = ["Each member may be listed only once.", "Every member must be a user id."],
        });

        var result = Assert.IsType<ObjectResult>(Run(error).Result);

        var problem = Assert.IsType<ValidationProblemDetails>(result.Value);
        Assert.Equal((400, "VALIDATION_FAILED"), (result.StatusCode!.Value, problem.Extensions["code"]));
        Assert.Equal(2, problem.Errors["members"].Length);
    }

    [Fact]
    public void OnException_OtherOrUnmapped_IsLeftForTheFramework()
    {
        Assert.False(Run(new InvalidOperationException("bug")).ExceptionHandled);
        Assert.False(Run(new UnmappedError()).ExceptionHandled);
    }

    [Fact]
    public void OnActionExecuting_InvalidModelState_Is400WithTheSameCode()
    {
        var actionContext = new ActionContext(Http(), new RouteData(), new ActionDescriptor());
        actionContext.ModelState.AddModelError("userId", "The value 'x' is not valid.");
        var context = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), controller: new object());
        var filter = new VaultProblemDetailsAttribute();

        filter.OnActionExecuting(context);
        filter.OnActionExecuted(new ActionExecutedContext(actionContext, [], new object()));

        var result = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal("VALIDATION_FAILED", Assert.IsType<ValidationProblemDetails>(result.Value).Extensions["code"]);
        Assert.True(filter.Order < -2000);
    }

    [Fact]
    public void VaultControllerBase_AppliesTheFilter()
    {
        Assert.True(typeof(VaultControllerBase).IsDefined(typeof(VaultProblemDetailsAttribute), inherit: true));
        Assert.True(typeof(VaultControllerBase).IsDefined(typeof(ApiControllerAttribute), inherit: true));
    }

    private sealed class UnmappedError() : VaultException("UNMAPPED", "A new error type without a status yet.");
}
