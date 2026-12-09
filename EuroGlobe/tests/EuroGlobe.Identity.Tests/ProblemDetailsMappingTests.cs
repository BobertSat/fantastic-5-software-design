using EuroGlobe.Api.Controllers.Identity;
using EuroGlobe.Identity.Documents;
using EuroGlobe.Identity.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests;

public sealed class ProblemDetailsMappingTests
{
    private static ExceptionContext Run(Exception exception)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMvcCore();
        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var context = new ExceptionContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), [])
        {
            Exception = exception,
        };

        new IdentityProblemDetailsAttribute().OnException(context);
        return context;
    }

    public static TheoryData<IdentityException, int, string> Errors => new()
    {
        { new IdentityValidationException(new Dictionary<string, string[]> { ["email"] = ["Bad."] }), 400, "VALIDATION_FAILED" },
        { new IdentityUnauthenticatedException(), 401, "UNAUTHENTICATED" },
        { new InvalidCredentialsException(), 401, "INVALID_CREDENTIALS" },
        { new EmailAlreadyRegisteredException(), 409, "EMAIL_TAKEN" },
        { TwoFactorLoginException.Required(), 401, "TWO_FACTOR_REQUIRED" },
        { TwoFactorLoginException.Invalid(), 401, "INVALID_TWO_FACTOR_CODE" },
        { TwoFactorStateException.AlreadyEnabled(), 409, "TWO_FACTOR_ALREADY_ENABLED" },
        { TwoFactorStateException.NotStarted(), 409, "TWO_FACTOR_SETUP_NOT_STARTED" },
        { new TwoFactorCodeRejectedException(), 422, "INVALID_TWO_FACTOR_CODE" },
        { new KycDocumentsMissingException([KycDocumentKind.IdentityDocument]), 422, "KYC_DOCUMENTS_MISSING" },
    };

    [Theory]
    [MemberData(nameof(Errors))]
    public void OnException_IdentityError_BecomesProblemWithCode(IdentityException error, int status, string code)
    {
        var context = Run(error);

        var result = Assert.IsType<ObjectResult>(context.Result);
        var problem = Assert.IsAssignableFrom<ProblemDetails>(result.Value);
        Assert.True(context.ExceptionHandled);
        Assert.Equal(status, result.StatusCode);
        Assert.Equal(code, problem.Extensions["code"]);
    }

    [Fact]
    public void OnException_ValidationError_ListsTheFields()
    {
        var context = Run(new IdentityValidationException(new Dictionary<string, string[]> { ["email"] = ["Bad.", "Worse."] }));

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<ObjectResult>(context.Result).Value);
        Assert.Equal(["Bad.", "Worse."], problem.Errors["email"]);
    }

    [Fact]
    public void OnException_OtherException_IsLeftToTheFramework()
    {
        var context = Run(new InvalidOperationException("boom"));

        Assert.Null(context.Result);
        Assert.False(context.ExceptionHandled);
    }
}
