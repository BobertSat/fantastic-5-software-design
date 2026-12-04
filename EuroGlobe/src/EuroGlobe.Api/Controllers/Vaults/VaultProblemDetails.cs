using EuroGlobe.Vaults.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace EuroGlobe.Api.Controllers.Vaults;

[ApiController]
[VaultProblemDetails]
public abstract class VaultControllerBase : ControllerBase;

// Vault errors as RFC 7807 problems with a machine-readable code (ADR-M018); other exceptions are left to the framework.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class VaultProblemDetailsAttribute : Attribute, IExceptionFilter, IActionFilter, IOrderedFilter
{
    // Runs before [ApiController]'s automatic 400 (order -2000), so a malformed body gets the same shape and code.
    public int Order => -3000;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid)
        {
            context.Result = Validation(context.HttpContext, context.ModelState, "The request body is not valid.");
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not VaultException error)
        {
            return;
        }

        if (error is VaultValidationException validation)
        {
            var modelState = new ModelStateDictionary();
            foreach (var (field, messages) in validation.Errors)
            {
                foreach (var message in messages)
                {
                    modelState.AddModelError(field, message);
                }
            }

            context.Result = Validation(context.HttpContext, modelState, error.Message);
            context.ExceptionHandled = true;
            return;
        }

        var status = StatusFor(error);
        if (status is null)
        {
            return;
        }

        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateProblemDetails(context.HttpContext, status, TitleFor(status.Value), detail: error.Message);
        problem.Extensions["code"] = error.Code;
        context.Result = new ObjectResult(problem) { StatusCode = status };
        context.ExceptionHandled = true;
    }

    internal static int? StatusFor(VaultException error) => error switch
    {
        VaultValidationException => StatusCodes.Status400BadRequest,
        VaultUnauthenticatedException => StatusCodes.Status401Unauthorized,
        VaultForbiddenException => StatusCodes.Status403Forbidden,
        VaultNotFoundException => StatusCodes.Status404NotFound,
        VaultConflictException => StatusCodes.Status409Conflict,
        VaultRuleViolationException => StatusCodes.Status422UnprocessableEntity,
        _ => null,
    };

    private static string TitleFor(int status) => status switch
    {
        StatusCodes.Status401Unauthorized => "Not signed in",
        StatusCodes.Status403Forbidden => "Not allowed",
        StatusCodes.Status404NotFound => "Not found",
        StatusCodes.Status409Conflict => "Not allowed in the current state",
        _ => "Business rule failed",
    };

    private static ObjectResult Validation(HttpContext httpContext, ModelStateDictionary modelState, string detail)
    {
        var factory = httpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateValidationProblemDetails(httpContext, modelState, StatusCodes.Status400BadRequest, detail: detail);
        problem.Extensions["code"] = VaultErrorCodes.ValidationFailed;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
    }
}
