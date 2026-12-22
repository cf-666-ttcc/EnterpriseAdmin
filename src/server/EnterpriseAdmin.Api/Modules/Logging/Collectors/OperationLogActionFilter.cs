using System.Diagnostics;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EnterpriseAdmin.Api.Modules.Logging.Collectors;

/// <summary>
/// Optional attribute to customize or explicitly include/exclude an endpoint from OperationLog capture.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class OperationLogAttribute : Attribute
{
    public string? Title { get; init; }
    public string? TitleKey { get; init; }
    public string? ModuleKey { get; init; }
    public string? ResourceType { get; init; }
    public bool Skip { get; init; }
}

/// <summary>
/// Global MVC action filter automatically capturing business write operations (and annotated read exports)
/// with localized Chinese operation title, module key, resource ID, masked request summary, duration,
/// outcome, client IP, IP location, browser, OS, and device type — zero manual service logging required.
/// </summary>
public sealed class OperationLogActionFilter(
    ILogPublisher publisher,
    IOperationTitleResolver titleResolver) : IAsyncActionFilter
{
    private static readonly HashSet<string> WriteMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "POST", "PUT", "PATCH", "DELETE"
    };

    // Sensitive read/export endpoints automatically captured as operation logs without coupling business controllers
    private static readonly HashSet<string> AuditedReadActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Jobs.DownloadResult"
    };

    // Auth login/logout/refresh are captured in dedicated AuthLog to avoid duplicate entries
    private static readonly HashSet<string> AuthHandledActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Auth.Login", "Auth.Logout", "Auth.Refresh", "Auth.Csrf"
    };

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor cad)
        {
            await next();
            return;
        }

        var methodAttr = cad.MethodInfo.GetCustomAttributes(typeof(OperationLogAttribute), inherit: true)
            .OfType<OperationLogAttribute>().FirstOrDefault();
        var classAttr = cad.ControllerTypeInfo.GetCustomAttributes(typeof(OperationLogAttribute), inherit: true)
            .OfType<OperationLogAttribute>().FirstOrDefault();

        if (methodAttr?.Skip == true || classAttr?.Skip == true)
        {
            await next();
            return;
        }

        var httpMethod = context.HttpContext.Request.Method;
        var controllerActionKey = $"{cad.ControllerName}.{cad.ActionName}";
        var isExplicit = methodAttr is not null || classAttr is not null || AuditedReadActions.Contains(controllerActionKey);
        if (!isExplicit && !WriteMethods.Contains(httpMethod))
        {
            await next();
            return;
        }

        if (!isExplicit && AuthHandledActions.Contains(controllerActionKey))
        {
            await next();
            return;
        }

        var requestPath = context.HttpContext.Request.Path.Value ?? "/";
        var resourceId = ExtractRouteResourceId(context.RouteData.Values);
        var requestSummary = BuildMaskedRequestSummary(context.ActionArguments);

        var sw = Stopwatch.StartNew();
        var executed = await next();
        sw.Stop();

        var resolved = titleResolver.Resolve(cad.ControllerName, cad.ActionName, httpMethod, requestPath);
        var title = methodAttr?.Title ?? classAttr?.Title ?? resolved.LocalizedTitle;
        var titleKey = methodAttr?.TitleKey ?? classAttr?.TitleKey ?? resolved.TitleKey;
        var moduleKey = methodAttr?.ModuleKey ?? classAttr?.ModuleKey ?? resolved.ModuleKey;
        var resourceType = methodAttr?.ResourceType ?? classAttr?.ResourceType ?? cad.ControllerName;

        // If a POST created an entity and returned an object with an Id/JobId property, capture it
        resourceId ??= ExtractResultResourceId(executed.Result);

        var (statusCode, outcome, failureCode) = DetermineOutcome(executed, context.HttpContext.Response.StatusCode);

        publisher.Publish(new OperationLogEvent
        {
            TraceId = !string.IsNullOrWhiteSpace(context.HttpContext.TraceIdentifier)
                ? context.HttpContext.TraceIdentifier
                : Activity.Current?.TraceId.ToString() ?? string.Empty,
            SpanId = Activity.Current?.SpanId.ToString(),
            Action = controllerActionKey,
            TitleKey = titleKey,
            LocalizedTitle = title,
            ModuleKey = moduleKey,
            ResourceType = resourceType,
            ResourceId = resourceId,
            HttpMethod = httpMethod,
            RequestPath = requestPath,
            StatusCode = statusCode,
            DurationMs = sw.ElapsedMilliseconds,
            Outcome = outcome,
            FailureCode = failureCode,
            RequestSummary = requestSummary
        });
    }

    private static (int StatusCode, string Outcome, string? FailureCode) DetermineOutcome(
        ActionExecutedContext executed, int responseStatusCode)
    {
        if (executed.Exception is not null && !executed.ExceptionHandled)
        {
            if (executed.Exception is ApiException apiEx)
            {
                var outcome = apiEx.StatusCode is 401 or 403
                    ? OperationOutcomes.Denied
                    : OperationOutcomes.Failure;
                return (apiEx.StatusCode, outcome, apiEx.Code);
            }
            return (500, OperationOutcomes.Failure, "UNHANDLED_EXCEPTION");
        }

        var status = executed.Result switch
        {
            ObjectResult objRes when objRes.StatusCode.HasValue => objRes.StatusCode.Value,
            StatusCodeResult scr => scr.StatusCode,
            _ => responseStatusCode > 0 ? responseStatusCode : 200
        };

        if (status is 401 or 403)
        {
            return (status, OperationOutcomes.Denied, status == 401 ? "UNAUTHORIZED" : "FORBIDDEN");
        }
        if (status >= 400)
        {
            return (status, OperationOutcomes.Failure, $"HTTP_{status}");
        }
        return (status, OperationOutcomes.Success, null);
    }

    private static string? ExtractRouteResourceId(RouteValueDictionary values)
    {
        string[] candidateKeys = ["id", "userId", "roleId", "departmentId", "fileId", "jobId", "sessionId", "key", "code", "name"];
        foreach (var key in candidateKeys)
        {
            if (values.TryGetValue(key, out var val) && val is not null)
            {
                var str = val.ToString();
                if (!string.IsNullOrWhiteSpace(str))
                {
                    return SensitiveDataMasker.Truncate(str, 128);
                }
            }
        }
        return null;
    }

    private static string? ExtractResultResourceId(IActionResult? result)
    {
        var value = result switch
        {
            ObjectResult or => or.Value,
            _ => null
        };
        if (value is null) return null;

        var type = value.GetType();
        var prop = type.GetProperty("Id") ?? type.GetProperty("JobId") ?? type.GetProperty("FileId");
        var idVal = prop?.GetValue(value)?.ToString();
        return string.IsNullOrWhiteSpace(idVal) ? null : SensitiveDataMasker.Truncate(idVal, 128);
    }

    private static string? BuildMaskedRequestSummary(IDictionary<string, object?> args)
    {
        if (args.Count == 0) return null;

        var filtered = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in args)
        {
            if (value is CancellationToken or HttpContext or Stream) continue;
            if (value is IFormFile file)
            {
                filtered[key] = new { file.FileName, file.ContentType, file.Length };
                continue;
            }
            if (value is IEnumerable<IFormFile> files)
            {
                filtered[key] = files.Select(f => new { f.FileName, f.ContentType, f.Length }).ToArray();
                continue;
            }
            filtered[key] = SensitiveDataMasker.IsSensitiveKey(key) ? "***" : value;
        }

        if (filtered.Count == 0) return null;

        try
        {
            var raw = JsonSerializer.Serialize(filtered);
            return SensitiveDataMasker.MaskJsonOrText(raw, 2000);
        }
        catch
        {
            return null;
        }
    }
}
