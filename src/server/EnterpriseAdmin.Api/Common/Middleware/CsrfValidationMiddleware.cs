using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using Microsoft.AspNetCore.Antiforgery;

namespace EnterpriseAdmin.Api.Common.Middleware;

/// <summary>
/// Enforces antiforgery CSRF token validation on all mutating /api/v1 requests (including login and logout).
/// </summary>
public sealed class CsrfValidationMiddleware(RequestDelegate next, IAntiforgery antiforgery)
{
    private static readonly HashSet<string> SafeMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        HttpMethods.Get,
        HttpMethods.Head,
        HttpMethods.Options,
        HttpMethods.Trace
    };

    public async Task InvokeAsync(HttpContext context, ILogPublisher publisher)
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && !SafeMethods.Contains(context.Request.Method))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                await publisher.PublishImmediateAsync(new PolicyHitLogEvent
                {
                    PolicyType = PolicyHitTypes.Csrf,
                    PolicyName = "AntiforgeryCsrfValidation",
                    Decision = PolicyDecisions.Deny,
                    DenyReasonCode = "CSRF_VALIDATION_FAILED",
                    HttpMethod = context.Request.Method,
                    RequestPath = context.Request.Path.Value
                }, context.RequestAborted);

                var problem = GlobalExceptionHandler.CreateProblem(
                    StatusCodes.Status400BadRequest,
                    "CSRF_VALIDATION_FAILED",
                    "CSRF 校验失败，请刷新页面后重试",
                    context.TraceIdentifier);

                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(
                    problem,
                    options: null,
                    contentType: "application/problem+json; charset=utf-8",
                    cancellationToken: context.RequestAborted);
                return;
            }
        }

        await next(context);
    }
}
