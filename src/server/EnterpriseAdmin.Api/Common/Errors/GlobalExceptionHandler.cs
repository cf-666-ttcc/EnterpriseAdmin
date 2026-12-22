using System.Diagnostics;
using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;
using EnterpriseAdmin.Api.Modules.Logging.Pipeline;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Common.Errors;

/// <summary>
/// Maps known domain exceptions, concurrency conflicts, bad HTTP requests, and unexpected errors
/// into RFC 9457 ProblemDetails with stable error codes and traceId, and records structured ExceptionLogs.
/// </summary>
public sealed partial class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted)
        {
            LogResponseAlreadyStarted(logger, exception.GetType().Name);
            return false;
        }

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            LogRequestAborted(logger, httpContext.Request.Method, httpContext.Request.Path.Value ?? string.Empty);
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var traceId = !string.IsNullOrWhiteSpace(httpContext.TraceIdentifier)
            ? httpContext.TraceIdentifier
            : Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        var problem = MapException(exception, traceId);
        var errorCode = problem.Extensions["code"]?.ToString();

        ExceptionDeduplicator.MarkCaptured(exception);

        if (problem.Status >= 500)
        {
            LogUnhandledException(logger, traceId, errorCode, exception);
            await TryRecordExceptionLogAsync(
                httpContext, exception, problem.Status ?? 500, errorCode, traceId, "Error", immediate: true, cancellationToken);
        }
        else
        {
            LogHandledApplicationError(logger, problem.Status, traceId, errorCode);
            var policyHolder = httpContext.RequestServices.GetService<LogRuntimePolicyHolder>();
            if (policyHolder?.Current.ExceptionLogRecord4xx == true)
            {
                await TryRecordExceptionLogAsync(
                    httpContext, exception, problem.Status ?? 400, errorCode, traceId, "Warning", immediate: false, cancellationToken);
            }
        }

        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json; charset=utf-8",
            cancellationToken: cancellationToken);
        return true;
    }

    public static ProblemDetails MapException(Exception exception, string traceId) =>
        exception switch
        {
            ApiException apiEx => CreateProblem(
                apiEx.StatusCode,
                apiEx.Code,
                apiEx.Title,
                traceId,
                apiEx.Message != apiEx.Title ? apiEx.Message : null,
                apiEx.Errors),

            DbUpdateConcurrencyException concurrencyEx => MapConcurrencyException(concurrencyEx, traceId),

            Exception ex when PostgresRetry.IsSerializationFailure(ex) => CreateProblem(
                StatusCodes.Status409Conflict,
                "CONCURRENCY_CONFLICT",
                "并发写入冲突",
                traceId,
                "并发事务发生冲突，请刷新后重试。"),

            DbUpdateException dbUpdateEx when IsUniqueConstraintViolation(dbUpdateEx) => CreateProblem(
                StatusCodes.Status409Conflict,
                "RESOURCE_CONFLICT",
                "资源冲突或已存在",
                traceId,
                "目标资源已存在或与现有唯一约束冲突，请刷新后重试。"),

            BadHttpRequestException badHttpEx => CreateProblem(
                badHttpEx.StatusCode,
                badHttpEx.StatusCode == StatusCodes.Status413PayloadTooLarge ? "PAYLOAD_TOO_LARGE" : "BAD_REQUEST",
                badHttpEx.StatusCode == StatusCodes.Status413PayloadTooLarge ? "请求体过大" : "请求格式错误",
                traceId),

            _ => CreateProblem(
                StatusCodes.Status500InternalServerError,
                "INTERNAL_SERVER_ERROR",
                "服务器内部错误",
                traceId)
        };

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException pgEx && pgEx.SqlState == PostgresErrorCodes.UniqueViolation;

    private static ProblemDetails MapConcurrencyException(DbUpdateConcurrencyException exception, string traceId)
    {
        var conflictEntity = exception.Entries
            .Select(e => e.Entity)
            .OfType<IConcurrencyConflictEntity>()
            .FirstOrDefault();

        if (conflictEntity is not null)
        {
            return CreateProblem(
                StatusCodes.Status409Conflict,
                conflictEntity.ConcurrencyErrorCode,
                conflictEntity.ConcurrencyErrorTitle,
                traceId,
                conflictEntity.ConcurrencyErrorDetail);
        }

        return CreateProblem(
            StatusCodes.Status409Conflict,
            "CONCURRENCY_CONFLICT",
            "数据版本冲突",
            traceId,
            "数据已被其他操作修改，请刷新后重试。");
    }

    public static ProblemDetails CreateProblem(
        int statusCode,
        string code,
        string title,
        string traceId,
        string? detail = null,
        IDictionary<string, string[]>? errors = null)
    {
        var problem = new ProblemDetails
        {
            Type = "about:blank",
            Title = title,
            Status = statusCode,
            Detail = detail
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = traceId;
        if (errors is { Count: > 0 })
        {
            problem.Extensions["errors"] = errors;
        }
        return problem;
    }

    private static async Task TryRecordExceptionLogAsync(
        HttpContext httpContext,
        Exception exception,
        int statusCode,
        string? errorCode,
        string traceId,
        string severity,
        bool immediate,
        CancellationToken ct)
    {
        try
        {
            var publisher = httpContext.RequestServices.GetService<ILogPublisher>();
            if (publisher is null)
            {
                return;
            }

            Guid? actorId = httpContext.User.TryGetUserId(out var uid) ? uid : null;
            var actorName = httpContext.User.FindFirst("display_name")?.Value
                ?? httpContext.User.FindFirst(ClaimTypes.Name)?.Value
                ?? httpContext.User.Identity?.Name;

            var ev = new ExceptionLogEvent
            {
                TraceId = traceId,
                SpanId = Activity.Current?.SpanId.ToString(),
                Source = ExceptionSources.Http,
                Severity = severity,
                HttpMethod = httpContext.Request.Method,
                RequestPath = httpContext.Request.Path.Value,
                QueryString = httpContext.Request.QueryString.HasValue ? httpContext.Request.QueryString.Value : null,
                StatusCode = statusCode,
                ErrorCode = errorCode,
                ExceptionType = exception.GetType().FullName ?? exception.GetType().Name,
                Message = exception.Message,
                StackTrace = exception.ToString(),
                ActorId = actorId,
                ActorName = actorName,
                ClientIp = ClientNetworkHelper.GetClientIp(httpContext),
                UserAgent = httpContext.Request.Headers.UserAgent.ToString()
            };

            if (immediate)
            {
                await publisher.PublishImmediateAsync(ev, ct);
            }
            else
            {
                publisher.Publish(ev);
            }
        }
        catch
        {
            // Logging failures must never shadow or break HTTP exception handling.
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Response already started; skipping ProblemDetails body for {ExceptionType}.")]
    private static partial void LogResponseAlreadyStarted(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Request aborted by client for {Method} {Path}.")]
    private static partial void LogRequestAborted(ILogger logger, string method, string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception (TraceId={TraceId}, Code={Code}).")]
    private static partial void LogUnhandledException(ILogger logger, string traceId, string? code, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Handled application error (Status={Status}, TraceId={TraceId}, Code={Code}).")]
    private static partial void LogHandledApplicationError(ILogger logger, int? status, string traceId, string? code);
}
