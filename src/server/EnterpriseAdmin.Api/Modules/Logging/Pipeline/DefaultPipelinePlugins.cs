using System.Diagnostics;
using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;
using Microsoft.AspNetCore.Http;

namespace EnterpriseAdmin.Api.Modules.Logging.Pipeline;

/// <summary>
/// Automatically enriches any log event with current TraceId, SpanId, Actor, SessionId,
/// ClientIp, offline IpLocation, Browser, OperatingSystem, DeviceType, and UTC timestamp.
/// </summary>
public sealed class HttpContextLogEnricher(
    IHttpContextAccessor httpContextAccessor,
    IIpLocationResolver ipLocationResolver,
    TimeProvider timeProvider) : ILogEnricher
{
    public int Order => -100;

    public void Enrich(ILogEvent logEvent)
    {
        if (logEvent.CreatedAtUtc == default)
        {
            logEvent.CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        }

        var http = httpContextAccessor.HttpContext;
        if (string.IsNullOrWhiteSpace(logEvent.TraceId))
        {
            logEvent.TraceId = !string.IsNullOrWhiteSpace(http?.TraceIdentifier)
                ? http!.TraceIdentifier
                : Activity.Current?.TraceId.ToString() ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(logEvent.SpanId))
        {
            logEvent.SpanId = Activity.Current?.SpanId.ToString();
        }

        if (http is not null)
        {
            if (logEvent.ActorId is null && http.User.TryGetUserId(out var parsedUserId))
            {
                logEvent.ActorId = parsedUserId;
            }

            if (string.IsNullOrWhiteSpace(logEvent.ActorName))
            {
                logEvent.ActorName = http.User.FindFirst("display_name")?.Value
                    ?? http.User.FindFirst(ClaimTypes.Name)?.Value
                    ?? http.User.Identity?.Name;
            }

            if (logEvent.SessionId is null && http.User.TryGetSessionId(out var parsedSessionId))
            {
                logEvent.SessionId = parsedSessionId;
            }

            if (string.IsNullOrWhiteSpace(logEvent.ClientIp))
            {
                logEvent.ClientIp = ClientNetworkHelper.GetClientIp(http);
            }

            if (string.IsNullOrWhiteSpace(logEvent.UserAgent))
            {
                logEvent.UserAgent = http.Request.Headers.UserAgent.ToString();
            }
        }

        if (string.IsNullOrWhiteSpace(logEvent.IpLocation) && !string.IsNullOrWhiteSpace(logEvent.ClientIp))
        {
            logEvent.IpLocation = ipLocationResolver.Resolve(logEvent.ClientIp);
        }

        if (!string.IsNullOrWhiteSpace(logEvent.UserAgent)
            && (string.IsNullOrWhiteSpace(logEvent.Browser)
                || string.IsNullOrWhiteSpace(logEvent.OperatingSystem)
                || string.IsNullOrWhiteSpace(logEvent.DeviceType)))
        {
            var device = DeviceClassifier.Classify(logEvent.UserAgent);
            logEvent.Browser ??= device.Browser;
            logEvent.OperatingSystem ??= device.OperatingSystem;
            logEvent.DeviceType ??= device.DeviceType;
        }
    }
}

/// <summary>
/// Evaluates runtime hot-reloaded policies and anti-recursion rules across log categories.
/// </summary>
public sealed class RuntimePolicyLogFilter(LogRuntimePolicyHolder policyHolder) : ILogFilter
{
    public int Order => 0;

    public bool ShouldCapture(ILogEvent logEvent)
    {
        var policy = policyHolder.Current;

        switch (logEvent)
        {
            case AccessLogEvent access:
                if (string.Equals(policy.AccessLogMode, "off", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                var isReadOnly = HttpMethods.IsGet(access.HttpMethod)
                    || HttpMethods.IsHead(access.HttpMethod)
                    || HttpMethods.IsOptions(access.HttpMethod);

                // Anti-recursion: never log healthy read queries to the logging endpoints themselves.
                if (isReadOnly && IsSelfLoggingEndpoint(access.RequestPath) && access.StatusCode < 400 && !access.IsSlow)
                {
                    return false;
                }

                if (string.Equals(policy.AccessLogMode, "mutations_and_errors", StringComparison.OrdinalIgnoreCase)
                    && isReadOnly
                    && access.StatusCode < 400
                    && !access.IsSlow)
                {
                    return false;
                }

                return true;

            case DataChangeLogEvent:
                return policy.DataChangeLogEnabled;

            case PolicyHitLogEvent hit:
                if (string.Equals(policy.PolicyHitLogMode, "off", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (string.Equals(hit.Decision, "Deny", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (string.Equals(policy.PolicyHitLogMode, "denies_only", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(hit.RequestPath) && IsSelfLoggingEndpoint(hit.RequestPath))
                {
                    return false;
                }

                if (string.Equals(policy.PolicyHitLogMode, "denies_and_mutations", StringComparison.OrdinalIgnoreCase))
                {
                    var isRead = string.IsNullOrWhiteSpace(hit.HttpMethod)
                        || HttpMethods.IsGet(hit.HttpMethod)
                        || HttpMethods.IsHead(hit.HttpMethod)
                        || HttpMethods.IsOptions(hit.HttpMethod);
                    return !isRead;
                }

                return true;

            case OutboundHttpLogEvent:
                return policy.OutboundHttpLogEnabled;

            default:
                return true;
        }
    }

    internal static bool IsSelfLoggingEndpoint(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && path.StartsWith("/api/v1/logging", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Mandatory redaction and safe field-length enforcement stage executed before any sink write.
/// </summary>
public sealed class SensitiveLogRedactor(LogRuntimePolicyHolder policyHolder) : ILogRedactor
{
    public int Order => 100;

    public void Redact(ILogEvent logEvent)
    {
        logEvent.TraceId = SensitiveDataMasker.Truncate(logEvent.TraceId, 128) ?? string.Empty;
        logEvent.SpanId = SensitiveDataMasker.Truncate(logEvent.SpanId, 64);
        logEvent.ActorName = SensitiveDataMasker.Truncate(logEvent.ActorName, 100);
        logEvent.ClientIp = SensitiveDataMasker.Truncate(logEvent.ClientIp, 64);
        logEvent.IpLocation = SensitiveDataMasker.Truncate(logEvent.IpLocation, 128);
        logEvent.UserAgent = SensitiveDataMasker.Truncate(logEvent.UserAgent, 512);
        logEvent.Browser = SensitiveDataMasker.Truncate(logEvent.Browser, 64);
        logEvent.OperatingSystem = SensitiveDataMasker.Truncate(logEvent.OperatingSystem, 64);
        logEvent.DeviceType = SensitiveDataMasker.Truncate(logEvent.DeviceType, 32);

        switch (logEvent)
        {
            case AccessLogEvent access:
                access.HttpMethod = SensitiveDataMasker.Truncate(access.HttpMethod, 16) ?? string.Empty;
                access.RequestPath = SensitiveDataMasker.Truncate(access.RequestPath, 512) ?? string.Empty;
                access.RouteTemplate = SensitiveDataMasker.Truncate(access.RouteTemplate, 256);
                access.QueryString = SensitiveDataMasker.MaskQueryString(access.QueryString, 1000);
                access.Referer = SensitiveDataMasker.MaskUrl(access.Referer, 512);
                break;

            case OperationLogEvent op:
                op.Action = SensitiveDataMasker.Truncate(op.Action, 128) ?? string.Empty;
                op.TitleKey = SensitiveDataMasker.Truncate(op.TitleKey, 128) ?? string.Empty;
                op.LocalizedTitle = SensitiveDataMasker.Truncate(op.LocalizedTitle, 200) ?? string.Empty;
                op.ModuleKey = SensitiveDataMasker.Truncate(op.ModuleKey, 64) ?? string.Empty;
                op.ResourceType = SensitiveDataMasker.Truncate(op.ResourceType, 100) ?? string.Empty;
                op.ResourceId = SensitiveDataMasker.Truncate(op.ResourceId, 128);
                op.HttpMethod = SensitiveDataMasker.Truncate(op.HttpMethod, 16) ?? string.Empty;
                op.RequestPath = SensitiveDataMasker.Truncate(op.RequestPath, 512) ?? string.Empty;
                op.Outcome = SensitiveDataMasker.Truncate(op.Outcome, 32) ?? "Success";
                op.FailureCode = SensitiveDataMasker.Truncate(op.FailureCode, 100);
                op.RequestSummary = SensitiveDataMasker.MaskJsonOrText(op.RequestSummary, 2000);
                break;

            case AuthLogEvent auth:
                auth.UserName = SensitiveDataMasker.Truncate(auth.UserName, 100) ?? string.Empty;
                auth.DisplayName = SensitiveDataMasker.Truncate(auth.DisplayName, 100);
                auth.EventType = SensitiveDataMasker.Truncate(auth.EventType, 32) ?? string.Empty;
                auth.FailureCode = SensitiveDataMasker.Truncate(auth.FailureCode, 100);
                auth.Reason = SensitiveDataMasker.MaskText(auth.Reason, 500);
                break;

            case ExceptionLogEvent ex:
                ex.Source = SensitiveDataMasker.Truncate(ex.Source, 32) ?? "Http";
                ex.Severity = SensitiveDataMasker.Truncate(ex.Severity, 16) ?? "Error";
                ex.HttpMethod = SensitiveDataMasker.Truncate(ex.HttpMethod, 16);
                ex.RequestPath = SensitiveDataMasker.Truncate(ex.RequestPath, 512);
                ex.QueryString = SensitiveDataMasker.MaskQueryString(ex.QueryString, 1000);
                ex.ErrorCode = SensitiveDataMasker.Truncate(ex.ErrorCode, 100);
                ex.ExceptionType = SensitiveDataMasker.Truncate(ex.ExceptionType, 256) ?? "Exception";
                ex.Message = SensitiveDataMasker.MaskText(ex.Message, 2000) ?? string.Empty;
                ex.StackTrace = SensitiveDataMasker.MaskText(ex.StackTrace, 8000);
                break;

            case DataChangeLogEvent dc:
                dc.EntityType = SensitiveDataMasker.Truncate(dc.EntityType, 128) ?? string.Empty;
                dc.TableName = SensitiveDataMasker.Truncate(dc.TableName, 128) ?? string.Empty;
                dc.EntityId = SensitiveDataMasker.Truncate(dc.EntityId, 128) ?? string.Empty;
                dc.Operation = SensitiveDataMasker.Truncate(dc.Operation, 24) ?? "Update";
                foreach (var f in dc.Fields)
                {
                    f.FieldName = SensitiveDataMasker.Truncate(f.FieldName, 128) ?? string.Empty;
                    f.FieldDisplayName = SensitiveDataMasker.Truncate(f.FieldDisplayName, 128);
                    f.BeforeValue = SensitiveDataMasker.MaskFieldValue(f.FieldName, f.BeforeValue, 2000);
                    f.AfterValue = SensitiveDataMasker.MaskFieldValue(f.FieldName, f.AfterValue, 2000);
                }
                dc.SummaryJson = SensitiveDataMasker.MaskJsonOrText(dc.SummaryJson, 8000) ?? "[]";
                break;

            case PermissionChangeLogEvent pc:
                pc.ChangeCategory = SensitiveDataMasker.Truncate(pc.ChangeCategory, 48) ?? string.Empty;
                pc.Operation = SensitiveDataMasker.Truncate(pc.Operation, 24) ?? "Update";
                pc.TargetType = SensitiveDataMasker.Truncate(pc.TargetType, 64) ?? string.Empty;
                pc.TargetId = SensitiveDataMasker.Truncate(pc.TargetId, 128) ?? string.Empty;
                pc.TargetName = SensitiveDataMasker.Truncate(pc.TargetName, 160);
                pc.PermissionCode = SensitiveDataMasker.Truncate(pc.PermissionCode, 128);
                pc.ScopeBefore = SensitiveDataMasker.Truncate(pc.ScopeBefore, 500);
                pc.ScopeAfter = SensitiveDataMasker.Truncate(pc.ScopeAfter, 500);
                pc.BeforeJson = SensitiveDataMasker.MaskJsonOrText(pc.BeforeJson, 4000);
                pc.AfterJson = SensitiveDataMasker.MaskJsonOrText(pc.AfterJson, 4000);
                break;

            case PolicyHitLogEvent ph:
                ph.PolicyType = SensitiveDataMasker.Truncate(ph.PolicyType, 48) ?? string.Empty;
                ph.PolicyName = SensitiveDataMasker.Truncate(ph.PolicyName, 160) ?? string.Empty;
                ph.RequiredPermissions = SensitiveDataMasker.Truncate(ph.RequiredPermissions, 500);
                ph.MatchedPermission = SensitiveDataMasker.Truncate(ph.MatchedPermission, 128);
                ph.DataScopeType = SensitiveDataMasker.Truncate(ph.DataScopeType, 32);
                ph.Decision = SensitiveDataMasker.Truncate(ph.Decision, 16) ?? "Allow";
                ph.DenyReasonCode = SensitiveDataMasker.Truncate(ph.DenyReasonCode, 100);
                ph.HttpMethod = SensitiveDataMasker.Truncate(ph.HttpMethod, 16);
                ph.RequestPath = SensitiveDataMasker.Truncate(ph.RequestPath, 512);
                ph.ResourceType = SensitiveDataMasker.Truncate(ph.ResourceType, 100);
                ph.ResourceId = SensitiveDataMasker.Truncate(ph.ResourceId, 128);
                break;

            case OutboundHttpLogEvent oh:
                var bodyMax = Math.Clamp(policyHolder.Current.OutboundHttpBodyMaxLength, 256, 8192);
                oh.ClientName = SensitiveDataMasker.Truncate(oh.ClientName, 100) ?? "default";
                oh.HttpMethod = SensitiveDataMasker.Truncate(oh.HttpMethod, 16) ?? string.Empty;
                oh.TargetUrl = SensitiveDataMasker.MaskUrl(oh.TargetUrl, 1000) ?? string.Empty;
                oh.TargetHost = SensitiveDataMasker.Truncate(oh.TargetHost, 256) ?? string.Empty;
                oh.RequestHeadersSummary = SensitiveDataMasker.MaskJsonOrText(oh.RequestHeadersSummary, 2000);
                oh.RequestBodySummary = SensitiveDataMasker.MaskJsonOrText(oh.RequestBodySummary, bodyMax);
                oh.ResponseBodySummary = SensitiveDataMasker.MaskJsonOrText(oh.ResponseBodySummary, bodyMax);
                oh.ErrorType = SensitiveDataMasker.Truncate(oh.ErrorType, 160);
                oh.ErrorMessage = SensitiveDataMasker.MaskText(oh.ErrorMessage, 2000);
                break;

            case SystemEventLogEvent se:
                se.EventCategory = SensitiveDataMasker.Truncate(se.EventCategory, 32) ?? SystemEventCategories.BackgroundJob;
                se.EventName = SensitiveDataMasker.Truncate(se.EventName, 160) ?? string.Empty;
                se.Direction = SensitiveDataMasker.Truncate(se.Direction, 24) ?? SystemEventDirections.Executed;
                se.Status = SensitiveDataMasker.Truncate(se.Status, 24) ?? SystemEventStatuses.Succeeded;
                se.Target = SensitiveDataMasker.Truncate(se.Target, 256);
                se.Summary = SensitiveDataMasker.MaskJsonOrText(se.Summary, 2000);
                se.ErrorCode = SensitiveDataMasker.Truncate(se.ErrorCode, 100);
                se.ErrorMessage = SensitiveDataMasker.MaskText(se.ErrorMessage, 2000);
                break;
        }
    }
}
