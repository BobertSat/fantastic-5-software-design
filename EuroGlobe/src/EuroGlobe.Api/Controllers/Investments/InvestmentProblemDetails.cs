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

        if (context.Exception is InvestmentRuleException rule)
        {
            var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
            var problem = factory.CreateProblemDetails(context.HttpContext, StatusCodes.Status422UnprocessableEntity,
                "Business rule failed", detail: rule.Message);
            problem.Extensions["code"] = rule.Code;
            context.Result = new ObjectResult(problem) { StatusCode = StatusCodes.Status422UnprocessableEntity };
            context.ExceptionHandled = true;
        }
    }

    private static ObjectResult Validation(HttpContext httpContext, ModelStateDictionary modelState, string detail)
    {
        var factory = httpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problem = factory.CreateValidationProblemDetails(httpContext, modelState, StatusCodes.Status400BadRequest, detail: detail);
        problem.Extensions["code"] = InvestmentException.ValidationFailed;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
    }
}
