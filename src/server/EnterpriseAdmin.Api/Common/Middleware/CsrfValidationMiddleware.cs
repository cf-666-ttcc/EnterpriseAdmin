using EnterpriseAdmin.Api.Common.Errors;
using Microsoft.AspNetCore.Antiforgery;

namespace EnterpriseAdmin.Api.Common.Middleware;

/// <summary>
/// Enforces antiforgery CSRF token validation on all mutating /api/v1 requests (including login and logout).
/// </summary>
public sealed class CsrfValidationMiddleware
{
    private static readonly HashSet<string> SafeMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        HttpMethods.Get,
        HttpMethods.Head,
        HttpMethods.Options,
        HttpMethods.Trace
    };

    private readonly RequestDelegate _next;
    private readonly IAntiforgery _antiforgery;

    public CsrfValidationMiddleware(RequestDelegate next, IAntiforgery antiforgery)
    {
        _next = next;
        _antiforgery = antiforgery;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase)
            && !SafeMethods.Contains(context.Request.Method))
        {
            try
            {
                await _antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                var problem = GlobalExceptionHandler.CreateProblem(
                    StatusCodes.Status400BadRequest,
                    "CSRF_VALIDATION_FAILED",
                    "CSRF 校验失败，请刷新页面后重试",
                    context.TraceIdentifier);

                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.ContentType = "application/problem+json; charset=utf-8";
                await context.Response.WriteAsJsonAsync(problem, context.RequestAborted);
                return;
            }
        }

        await _next(context);
    }
}
