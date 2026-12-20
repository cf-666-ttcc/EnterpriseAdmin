using System.Globalization;
using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EnterpriseAdmin.Api.Modules.Audit.Filters;

/// <summary>
/// Declaratively specifies business action and resource type for automatic operation audit logging.
/// Eliminates repetitive manual IAuditWriter boilerplate for standard endpoints.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AuditActionAttribute(string action, string? resourceType = null) : Attribute
{
    public string Action { get; } = action;
    public string? ResourceType { get; init; } = resourceType;
    public string ResourceIdRouteKey { get; init; } = "id";
}

/// <summary>
/// Opts a controller or action out of automatic operation audit fallback logging.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class SkipAutoAuditAttribute : Attribute;

/// <summary>
/// Automatically records operation audit logs for controller write endpoints (POST/PUT/PATCH/DELETE)
/// or actions decorated with [AuditAction], skipping seamlessly whenever explicit IAuditWriter calls
/// have already recorded the event in the current request scope.
/// </summary>
public sealed class AutoAuditActionFilter(
    IAuditWriter auditWriter,
    IStructuredLogWriter structuredLogWriter,
    TimeProvider timeProvider) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();

        try
        {
            if (auditWriter.HasRecordedInCurrentScope)
            {
                return;
            }

            if (context.ActionDescriptor is not ControllerActionDescriptor descriptor)
            {
                return;
            }

            var hasSkip = descriptor.MethodInfo.IsDefined(typeof(SkipAutoAuditAttribute), inherit: true)
                || descriptor.ControllerTypeInfo.IsDefined(typeof(SkipAutoAuditAttribute), inherit: true);
            if (hasSkip)
            {
                return;
            }

            var attr = descriptor.MethodInfo
                .GetCustomAttributes(typeof(AuditActionAttribute), inherit: true)
                .OfType<AuditActionAttribute>()
                .FirstOrDefault();

            var httpContext = context.HttpContext;
            var method = httpContext.Request.Method;
            var path = httpContext.Request.Path.Value ?? string.Empty;

            if (attr is null)
            {
                if (!IsMutationMethod(method))
                {
                    return;
                }

                if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith("/api/v1/auth/", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            // Unhandled 403 ApiExceptions are recorded immediately by GlobalExceptionHandler as Denied.
            if (executed.Exception is Common.Errors.ApiException { StatusCode: StatusCodes.Status403Forbidden }
                && !executed.ExceptionHandled)
            {
                return;
            }

            var outcome = ResolveOutcome(executed, httpContext.Response.StatusCode);
            if (outcome == "Denied" && auditWriter.HasRecordedDenial)
            {
                return;
            }

            var controllerName = descriptor.ControllerName;
            var action = attr?.Action
                ?? $"{controllerName.ToLowerInvariant()}.{descriptor.ActionName.ToLowerInvariant()}";
            var resourceType = attr?.ResourceType ?? controllerName;
            var resourceId = ResolveResourceId(context, attr?.ResourceIdRouteKey ?? "id");

            Guid? actorId = httpContext.User.TryGetUserId(out var parsedId) ? parsedId : null;
            var actorName = httpContext.User.FindFirst("display_name")?.Value
                ?? httpContext.User.FindFirst(ClaimTypes.Name)?.Value
                ?? httpContext.User.Identity?.Name
                ?? string.Empty;

            structuredLogWriter.EnqueueAudit(new AuditEvent
            {
                Id = Guid.CreateVersion7(),
                ActorId = actorId,
                ActorName = actorName,
                Action = action,
                ResourceType = resourceType,
                ResourceId = resourceId,
                Outcome = outcome,
                TraceId = httpContext.TraceIdentifier,
                ClientIp = ClientNetworkHelper.GetClientIp(httpContext),
                CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
            });
        }
        catch
        {
            // Automatic audit fallback must never break API responses.
        }
    }

    private static bool IsMutationMethod(string method) =>
        HttpMethods.IsPost(method)
        || HttpMethods.IsPut(method)
        || HttpMethods.IsPatch(method)
        || HttpMethods.IsDelete(method);

    private static string ResolveOutcome(ActionExecutedContext executed, int responseStatusCode)
    {
        if (executed.Exception is not null && !executed.ExceptionHandled)
        {
            return "Failure";
        }

        var statusCode = executed.Result switch
        {
            ObjectResult { StatusCode: int code } => code,
            StatusCodeResult statusResult => statusResult.StatusCode,
            _ => responseStatusCode
        };

        if (statusCode is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden)
        {
            return "Denied";
        }

        return statusCode >= 400 ? "Failure" : "Success";
    }

    private static string? ResolveResourceId(ActionExecutingContext context, string routeKey)
    {
        if (context.RouteData.Values.TryGetValue(routeKey, out var direct) && direct is not null)
        {
            return Convert.ToString(direct, CultureInfo.InvariantCulture);
        }

        if (context.ActionArguments.TryGetValue(routeKey, out var argVal) && argVal is not null)
        {
            return Convert.ToString(argVal, CultureInfo.InvariantCulture);
        }

        return null;
    }
}

/// <summary>
/// Automatically records FileLog entries for multipart uploads (IFormFile) and FileResult downloads
/// on any controller that does not already write explicit file logs through FilesController / JobsController.
/// </summary>
public sealed class AutoFileLogFilter(
    IStructuredLogWriter structuredLogWriter,
    TimeProvider timeProvider) : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var executed = await next();

        try
        {
            var httpContext = context.HttpContext;
            if (httpContext.Items.ContainsKey(StructuredLogContextKeys.FileLogRecorded))
            {
                return;
            }

            var path = httpContext.Request.Path.Value ?? string.Empty;
            if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var statusCode = httpContext.Response.StatusCode;
            var outcome = statusCode is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
                ? FileLogOutcomes.Denied
                : statusCode >= 400
                    ? FileLogOutcomes.Failed
                    : FileLogOutcomes.Success;

            if (context.Result is FileResult fileResult)
            {
                var sizeBytes = fileResult switch
                {
                    FileContentResult contentResult => contentResult.FileContents.LongLength,
                    _ => httpContext.Response.ContentLength ?? 0
                };

                var fileName = !string.IsNullOrWhiteSpace(fileResult.FileDownloadName)
                    ? fileResult.FileDownloadName
                    : Path.GetFileName(path);

                structuredLogWriter.EnqueueFile(new FileLog
                {
                    Id = Guid.CreateVersion7(),
                    OriginalFileName = string.IsNullOrWhiteSpace(fileName) ? "download" : fileName,
                    ContentType = fileResult.ContentType,
                    SizeBytes = Math.Max(0, sizeBytes),
                    Action = FileLogActions.Download,
                    Outcome = executed.Exception is null ? outcome : FileLogOutcomes.Failed,
                    TraceId = httpContext.TraceIdentifier,
                    CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
                });
                return;
            }

            if (httpContext.Request.HasFormContentType
                && httpContext.Request.Form.Files.Count > 0)
            {
                var utcNow = timeProvider.GetUtcNow().UtcDateTime;
                foreach (var file in httpContext.Request.Form.Files)
                {
                    structuredLogWriter.EnqueueFile(new FileLog
                    {
                        Id = Guid.CreateVersion7(),
                        OriginalFileName = string.IsNullOrWhiteSpace(file.FileName) ? file.Name : file.FileName,
                        ContentType = file.ContentType,
                        SizeBytes = Math.Max(0, file.Length),
                        Action = FileLogActions.Upload,
                        Outcome = executed.Exception is null ? outcome : FileLogOutcomes.Failed,
                        TraceId = httpContext.TraceIdentifier,
                        CreatedAtUtc = utcNow
                    });
                }
            }
        }
        catch
        {
            // Automatic file log fallback must never break API responses.
        }
    }
}
