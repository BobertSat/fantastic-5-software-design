using EuroGlobe.Identity.Cards;
using EuroGlobe.Identity.Documents;
using EuroGlobe.Identity.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace EuroGlobe.Api.Controllers.Identity;

/// <summary>Base for identity controllers: thin, and every module error becomes a problem response.</summary>
[ApiController]
[IdentityProblemDetails]
public abstract class IdentityControllerBase : ControllerBase;

/// <summary>
/// Maps <see cref="IdentityException"/> types to RFC 7807 responses with a machine-readable <c>code</c>, the same
/// shape as the mortgage module (ADR-M018). Other exceptions are left to the framework (500).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class IdentityProblemDetailsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not IdentityException error || StatusFor(error) is not { } status)
        {
            return;
        }

        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        ProblemDetails problem;
        if (error is IdentityValidationException validation)
        {
            var modelState = new ModelStateDictionary();
            foreach (var (field, messages) in validation.Errors)
            {
                foreach (var message in messages)
                {
                    modelState.AddModelError(field, message);
                }
            }

            problem = factory.CreateValidationProblemDetails(context.HttpContext, modelState, status, detail: error.Message);
        }
        else
        {
            problem = factory.CreateProblemDetails(context.HttpContext, status, TitleFor(status), detail: error.Message);
        }

        problem.Extensions["code"] = error.Code;
        context.Result = new ObjectResult(problem) { StatusCode = status };
        context.ExceptionHandled = true;
    }

    internal static int? StatusFor(IdentityException error) => error switch
    {
        IdentityValidationException => StatusCodes.Status400BadRequest,
        IdentityUnauthenticatedException or InvalidCredentialsException or TwoFactorLoginException => StatusCodes.Status401Unauthorized,
        CardAccessDeniedException => StatusCodes.Status403Forbidden,
        CardNotFoundException or KycDocumentNotFoundException => StatusCodes.Status404NotFound,
        EmailAlreadyRegisteredException or TwoFactorStateException or InvalidCardStateException => StatusCodes.Status409Conflict,
        TwoFactorCodeRejectedException or CardRuleViolationException or KycDocumentsMissingException => StatusCodes.Status422UnprocessableEntity,
        _ => null,
    };

    private static string TitleFor(int status) => status switch
    {
        StatusCodes.Status401Unauthorized => "Not signed in",
        StatusCodes.Status403Forbidden => "Not allowed",
        StatusCodes.Status404NotFound => "Not found",
        StatusCodes.Status422UnprocessableEntity => "Business rule failed",
        _ => "Conflict",
    };
}
