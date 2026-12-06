using EuroGlobe.Investments.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace EuroGlobe.Api.Controllers.Investments;

// Investment errors as RFC 7807 problems with a machine-readable code, the same shape as Vaults (ADR-M018, ADR-I007).
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class InvestmentProblemDetailsAttribute : Attribute, IExceptionFilter, IActionFilter, IOrderedFilter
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
        if (context.Exception is InvestmentValidationException validation)
        {
            var modelState = new ModelStateDictionary();
            modelState.AddModelError(validation.Field, validation.Message);
            context.Result = Validation(context.HttpContext, modelState, validation.Message);
            context.ExceptionHandled = true;
            return;
        }

        if (context.Exception is InvestmentException error)
        {
            var (status, title) = Map(error);
            var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
            var problem = factory.CreateProblemDetails(context.HttpContext, status, title, detail: error.Message);
            problem.Extensions["code"] = error.Code;
            context.Result = new ObjectResult(problem) { StatusCode = status };
            context.ExceptionHandled = true;
        }
    }

    private static (int Status, string Title) Map(InvestmentException error) => error switch
    {
        InvestmentForbiddenException => (StatusCodes.Status403Forbidden, "Confirmation failed"),
        InvestmentNotFoundException => (StatusCodes.Status404NotFound, "Not found"),
        InvestmentUnavailableException => (StatusCodes.Status503ServiceUnavailable, "Try again later"),
        _ => (StatusCodes.Status422UnprocessableEntity, "Business rule failed"),
    };

    private static ObjectResult Validation(HttpContext httpContext, ModelStateDictionary modelState, string detail)
    {
        var factory = httpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateValidationProblemDetails(httpContext, modelState, StatusCodes.Status400BadRequest, detail: detail);
        problem.Extensions["code"] = InvestmentException.ValidationFailed;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
    }
}
