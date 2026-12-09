using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Mortgages;

/// <summary>
/// Documents an error response as RFC 7807 <c>application/problem+json</c> with the extra <c>code</c> field
/// (ADR-M018), so the OpenAPI document shows the real error body instead of plain JSON or text.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class ProblemResponseAttribute(int statusCode)
    : ProducesResponseTypeAttribute(typeof(ProblemDetails), statusCode, "application/problem+json");
