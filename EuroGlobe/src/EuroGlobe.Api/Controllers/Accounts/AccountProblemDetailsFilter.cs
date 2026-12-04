using EuroGlobe.Contracts.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace EuroGlobe.Api.Controllers.Accounts;

// Registered for every controller: an account error from any module becomes problem+json with a code (ADR-A001, ADR-M018 shape).
public sealed class AccountProblemDetailsFilter(ProblemDetailsFactory problems) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not AccountOperationException error)
        {
            return;
        }

        var status = StatusFor(error.Code);
        var problem = problems.CreateProblemDetails(context.HttpContext, status, TitleFor(status), detail: error.Message);
        problem.Extensions["code"] = error.Code;
        context.Result = new ObjectResult(problem) { StatusCode = status };
        context.ExceptionHandled = true;
    }

    public static int StatusFor(string code) => code switch
    {
        AccountOperationException.ValidationFailed => StatusCodes.Status400BadRequest,
        AccountOperationException.GroupAccountDebit or AccountOperationException.TransferForbidden => StatusCodes.Status403Forbidden,
        AccountOperationException.AccountNotFound => StatusCodes.Status404NotFound,
        AccountOperationException.AccountNotActive or AccountOperationException.ConcurrentUpdate => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status422UnprocessableEntity,
    };

    private static string TitleFor(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "Invalid request",
        StatusCodes.Status403Forbidden => "Not allowed",
        StatusCodes.Status404NotFound => "Not found",
        StatusCodes.Status409Conflict => "Not allowed in the current state",
        _ => "Business rule failed",
    };
}
