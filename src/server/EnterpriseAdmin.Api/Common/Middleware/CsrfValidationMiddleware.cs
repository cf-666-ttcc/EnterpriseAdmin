using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Audit.Services;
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

    public async Task InvokeAsync(HttpContext context, IAuditWriter auditWriter)
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && !SafeMethods.Contains(context.Request.Method))
        {
            try
            {
                await _antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                var actorId = Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedId)
                    ? parsedId
                    : (Guid?)null;
                var actorName = context.User.Identity?.Name ?? "anonymous";

                await auditWriter.WriteImmediateAsync(
                    new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                        actorId,
                        actorName,
                        "security.csrf_rejected",
                        "HttpRequest",
                        context.Request.Path.Value,
                        "Denied",
                        context.TraceIdentifier,
                        new Dictionary<string, object?>
                        {
                            ["failureCode"] = "CSRF_VALIDATION_FAILED"
                        }
                    ),

                    context.RequestAborted
                );

                var problem = GlobalExceptionHandler.CreateProblem(
                    StatusCodes.Status400BadRequest,
                    "CSRF_VALIDATION_FAILED",
                    "CSRF 校验失败，请刷新页面后重试",
                    context.TraceIdentifier);

                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json; charset=utf-8", cancellationToken: context.RequestAborted);
                return;
            }
        }

        await _next(context);
    }
}
