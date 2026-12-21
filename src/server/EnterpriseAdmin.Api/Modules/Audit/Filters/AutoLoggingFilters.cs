using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Files;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EnterpriseAdmin.Api.Modules.Audit.Filters;

/// <summary>
/// Automatically records operation audit logs for all API write endpoints (POST/PUT/PATCH/DELETE)
/// and sensitive export download endpoints without requiring manual attributes or service-level IAuditWriter calls.
/// </summary>
public sealed class AutoAuditActionFilter(
    IAuditWriter auditWriter,
    IStructuredLogWriter structuredLogWriter,
    TimeProvider timeProvider) : IAsyncActionFilter
{
    private static readonly JsonSerializerOptions MetadataJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();

        try
        {
            if (context.ActionDescriptor is not ControllerActionDescriptor descriptor)
            {
                return;
            }

            var httpContext = context.HttpContext;
            var method = httpContext.Request.Method;
            var path = httpContext.Request.Path.Value ?? string.Empty;

            if (!ShouldAutoAudit(method, path))
            {
                return;
            }

            // Unhandled 403 ApiExceptions are recorded immediately by GlobalExceptionHandler as Denied.
            if (executed.Exception is ApiException { StatusCode: StatusCodes.Status403Forbidden }
                && !executed.ExceptionHandled)
            {
                return;
            }

            var outcome = ResolveOutcome(executed, httpContext.Response.StatusCode);
            if (outcome == "Denied" && auditWriter.HasRecordedDenial)
            {
                return;
            }

            // Service-level audit events carry the business resource and metadata and are committed
            // with the operation. Do not add a second route-derived success event for that request.
            if (outcome == "Success" && auditWriter.HasStagedSuccess)
            {
                return;
            }

            var controllerName = descriptor.ControllerName;
            var action = $"{controllerName.ToLowerInvariant()}.{descriptor.ActionName.ToLowerInvariant()}";
            var resourceType = controllerName;
            var resourceId = ResolveResourceId(context, executed);

            var (actorId, actorName) = ResolveActor(httpContext, context, executed);
            string? metadataJson = null;
            if (executed.Exception is ApiException apiEx && !string.IsNullOrWhiteSpace(apiEx.Code))
            {
                metadataJson = JsonSerializer.Serialize(
                    new Dictionary<string, object?> { ["failureCode"] = apiEx.Code },
                    MetadataJsonOptions);
            }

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
                MetadataJson = metadataJson,
                CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
            });
        }
        catch
        {
            // Automatic audit logging must never break API responses.
        }
    }

    private static bool ShouldAutoAudit(string method, string path)
    {
        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (IsMutationMethod(method))
        {
            return true;
        }

        // Also capture sensitive job export result downloads automatically.
        return HttpMethods.IsGet(method)
            && path.Contains("/jobs/", StringComparison.OrdinalIgnoreCase)
            && path.EndsWith("/result", StringComparison.OrdinalIgnoreCase);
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

    private static string? ResolveResourceId(ActionExecutingContext context, ActionExecutedContext executed)
    {
        if (context.RouteData.Values.TryGetValue("id", out var direct) && direct is not null)
        {
            return Convert.ToString(direct, CultureInfo.InvariantCulture);
        }

        if (context.ActionArguments.TryGetValue("id", out var argVal) && argVal is not null)
        {
            return Convert.ToString(argVal, CultureInfo.InvariantCulture);
        }

        foreach (var kv in context.RouteData.Values)
        {
            if (kv.Key.EndsWith("Id", StringComparison.OrdinalIgnoreCase) && kv.Value is not null)
            {
                return Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
            }
        }

        if (executed.Result is ObjectResult { Value: { } value })
        {
            var type = value.GetType();
            var idProp = type.GetProperty("Id", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                ?? type.GetProperty("JobId", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            var idVal = idProp?.GetValue(value);
            if (idVal is not null)
            {
                return Convert.ToString(idVal, CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    private static (Guid? ActorId, string ActorName) ResolveActor(
        HttpContext httpContext,
        ActionExecutingContext context,
        ActionExecutedContext executed)
    {
        Guid? actorId = httpContext.User.TryGetUserId(out var parsedId) ? parsedId : null;
        var actorName = httpContext.User.FindFirst("display_name")?.Value
            ?? httpContext.User.FindFirst(ClaimTypes.Name)?.Value
            ?? httpContext.User.Identity?.Name
            ?? string.Empty;

        // For anonymous endpoints like /api/v1/auth/login, extract actor info from response or request payload.
        if (actorId is null && executed.Result is ObjectResult { Value: { } value })
        {
            var type = value.GetType();
            var userIdProp = type.GetProperty("UserId", BindingFlags.Public | BindingFlags.Instance);
            if (userIdProp?.GetValue(value) is Guid uid)
            {
                actorId = uid;
            }

            if (string.IsNullOrWhiteSpace(actorName))
            {
                var displayProp = type.GetProperty("DisplayName", BindingFlags.Public | BindingFlags.Instance)
                    ?? type.GetProperty("UserName", BindingFlags.Public | BindingFlags.Instance);
                if (displayProp?.GetValue(value) is string name && !string.IsNullOrWhiteSpace(name))
                {
                    actorName = name;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(actorName))
        {
            foreach (var arg in context.ActionArguments.Values)
            {
                if (arg is null) continue;
                var userNameProp = arg.GetType().GetProperty("UserName", BindingFlags.Public | BindingFlags.Instance);
                if (userNameProp?.GetValue(arg) is string uname && !string.IsNullOrWhiteSpace(uname))
                {
                    actorName = uname.Trim();
                    break;
                }
            }
        }

        return (actorId, actorName);
    }
}

/// <summary>
/// Automatically records FileLog entries for multipart uploads (IFormFile) and FileResult downloads/previews
/// across all API controllers without requiring manual EnqueueFile calls.
/// </summary>
public sealed class AutoFileLogFilter(
    IStructuredLogWriter structuredLogWriter,
    TimeProvider timeProvider) : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var start = Stopwatch.GetTimestamp();
        var executed = await next();
        var durationMs = (long)Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds);

        try
        {
            var httpContext = context.HttpContext;
            var path = httpContext.Request.Path.Value ?? string.Empty;
            if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var statusCode = httpContext.Response.StatusCode;
            var outcome = executed.Exception is not null
                ? FileLogOutcomes.Failed
                : statusCode is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
                    ? FileLogOutcomes.Denied
                    : statusCode >= 400
                        ? FileLogOutcomes.Failed
                        : FileLogOutcomes.Success;

            if (context.Result is FileResult fileResult)
            {
                var sizeBytes = fileResult switch
                {
                    FileContentResult contentResult => contentResult.FileContents.LongLength,
                    FileStreamResult streamResult when streamResult.FileStream.CanSeek => TryGetStreamLength(streamResult.FileStream),
                    _ => httpContext.Response.ContentLength ?? 0
                };

                var fileName = !string.IsNullOrWhiteSpace(fileResult.FileDownloadName)
                    ? fileResult.FileDownloadName
                    : Path.GetFileName(path);

                var action = path.EndsWith("/preview", StringComparison.OrdinalIgnoreCase)
                    ? FileLogActions.Preview
                    : path.Contains("/jobs/", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/result", StringComparison.OrdinalIgnoreCase)
                        ? FileLogActions.JobResultDownload
                        : FileLogActions.Download;

                Guid? fileId = null;
                if (action is FileLogActions.Download or FileLogActions.Preview
                    && context.RouteData.Values.TryGetValue("id", out var routeId)
                    && Guid.TryParse(Convert.ToString(routeId, CultureInfo.InvariantCulture), out var parsedFileId))
                {
                    fileId = parsedFileId;
                }

                structuredLogWriter.EnqueueFile(new FileLog
                {
                    Id = Guid.CreateVersion7(),
                    FileId = fileId,
                    OriginalFileName = string.IsNullOrWhiteSpace(fileName) ? "download" : fileName,
                    ContentType = fileResult.ContentType,
                    SizeBytes = Math.Max(0, sizeBytes),
                    Action = action,
                    Outcome = outcome,
                    DurationMs = durationMs,
                    TraceId = httpContext.TraceIdentifier,
                    CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
                });
                return;
            }

            if (httpContext.Request.HasFormContentType
                && httpContext.Request.Form.Files.Count > 0)
            {
                var utcNow = timeProvider.GetUtcNow().UtcDateTime;

                if (context.Result is ObjectResult { Value: IFileMetadataSnapshot storedDto })
                {
                    structuredLogWriter.EnqueueFile(new FileLog
                    {
                        Id = Guid.CreateVersion7(),
                        FileId = storedDto.Id,
                        OriginalFileName = storedDto.OriginalFileName,
                        ContentType = storedDto.ContentType,
                        SizeBytes = Math.Max(0, storedDto.SizeBytes),
                        Purpose = storedDto.Purpose,
                        Action = FileLogActions.Upload,
                        Outcome = outcome,
                        DurationMs = durationMs,
                        TraceId = httpContext.TraceIdentifier,
                        CreatedAtUtc = utcNow
                    });
                    return;
                }

                var queryPurpose = httpContext.Request.Query["purpose"].ToString();
                foreach (var file in httpContext.Request.Form.Files)
                {
                    structuredLogWriter.EnqueueFile(new FileLog
                    {
                        Id = Guid.CreateVersion7(),
                        OriginalFileName = string.IsNullOrWhiteSpace(file.FileName) ? file.Name : file.FileName,
                        ContentType = file.ContentType,
                        SizeBytes = Math.Max(0, file.Length),
                        Purpose = string.IsNullOrWhiteSpace(queryPurpose) ? null : queryPurpose.Trim().ToLowerInvariant(),
                        Action = FileLogActions.Upload,
                        Outcome = outcome,
                        DurationMs = durationMs,
                        TraceId = httpContext.TraceIdentifier,
                        CreatedAtUtc = utcNow
                    });
                }
            }
        }
        catch
        {
            // Automatic file logging must never break API responses.
        }
    }

    private static long TryGetStreamLength(Stream stream)
    {
        try
        {
            return stream.Length;
        }
        catch
        {
            return 0;
        }
    }
}
