using EuroGlobe.Leasing.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace EuroGlobe.Api.Controllers.Leasing;

// Turns leasing errors into ProblemDetails with a "code" extension, the same shape as the demo endpoints (ADR-L004).
[AttributeUsage(AttributeTargets.Class)]
internal sealed class LeasingExceptionFilter : Attribute, IExceptionFilter, IActionFilter, IOrderedFilter
{
    internal const string ValidationCode = "LEASING_VALIDATION";

    // Runs before [ApiController]'s automatic 400 (order -2000), so a malformed body gets the same shape and code.
    public int Order => -3000;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid)
        {
            context.Result = Validation(context.HttpContext, context.ModelState);
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not LeasingException error)
        {
            return;
        }

        if (error is LeasingValidationException validation)
        {
            var modelState = new ModelStateDictionary();
            foreach (var (field, messages) in validation.Errors)
            {
                foreach (var message in messages)
                {
                    modelState.AddModelError(field, message);
                }
            }

            context.Result = Validation(context.HttpContext, modelState);
            context.ExceptionHandled = true;
            return;
        }

        int? status = error switch
        {
            LeasingUnauthenticatedException => StatusCodes.Status401Unauthorized,
            InvalidTotpException => StatusCodes.Status403Forbidden,
            LeasingNotFoundException => StatusCodes.Status404NotFound,
            InvalidLeasingStateException => StatusCodes.Status409Conflict,
            LeasingRuleViolationException => StatusCodes.Status422UnprocessableEntity,
            _ => null,
        };
        if (status is null)
        {
            return;
        }

        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateProblemDetails(context.HttpContext, status.Value, error.Message);
        problem.Extensions["code"] = error.Code;
        context.Result = new ObjectResult(problem) { StatusCode = status };
        context.ExceptionHandled = true;
    }

    private static ObjectResult Validation(HttpContext httpContext, ModelStateDictionary modelState)
    {
        var factory = httpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateValidationProblemDetails(httpContext, modelState, StatusCodes.Status400BadRequest,
            "The leasing request is not valid.");
        problem.Extensions["code"] = ValidationCode;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
    }
}
