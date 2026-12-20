using System.Diagnostics;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Common.Errors;

/// <summary>
/// Maps known domain exceptions, concurrency conflicts, bad HTTP requests, and unexpected errors
/// into RFC 9457 ProblemDetails with stable error codes and traceId.
/// </summary>
public sealed partial class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted)
        {
            LogResponseAlreadyStarted(_logger, exception.GetType().Name);
            return false;
        }

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            LogRequestAborted(_logger, httpContext.Request.Method, httpContext.Request.Path.Value ?? string.Empty);
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var traceId = !string.IsNullOrWhiteSpace(httpContext.TraceIdentifier)
            ? httpContext.TraceIdentifier
            : Activity.Current?.Id ?? Guid.NewGuid().ToString("N");
        var problem = MapException(exception, traceId);
        var errorCode = problem.Extensions["code"]?.ToString();

        if (exception is ApiException { StatusCode: StatusCodes.Status403Forbidden } denial)
        {
            var audit = httpContext.RequestServices.GetRequiredService<IAuditWriter>();
            // Domain-specific denials (such as self-approval) already carry their resource and action.
            if (!audit.HasRecordedDenial)
            {
                var auth = httpContext.RequestServices.GetRequiredService<IAuthorizationScopeService>();
                var actor = await auth.GetCurrentUserContextAsync(httpContext.User.GetRequiredUserId(), cancellationToken);
                await audit.WriteImmediateAsync(
                    new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                        actor.UserId,
                        actor.DisplayName,
                        "security.permission_denied",
                        "HttpRequest",
                        httpContext.Request.Path.Value,
                        "Denied",
                        traceId,
                        new Dictionary<string, object?>
                        {
                            ["failureCode"] = denial.Code
                        }
                    ),

                    cancellationToken
                );
            }
        }

        if (problem.Status >= 500)
        {
            LogUnhandledException(_logger, traceId, errorCode, exception);
        }
        else
        {
            LogHandledApplicationError(_logger, problem.Status, traceId, errorCode);
        }

        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json; charset=utf-8", cancellationToken: cancellationToken);
        return true;
    }

    public static ProblemDetails MapException(Exception exception, string traceId)
    {
        return exception switch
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
    }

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Response already started; skipping ProblemDetails body for {ExceptionType}.")]
    private static partial void LogResponseAlreadyStarted(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Request aborted by client for {Method} {Path}.")]
    private static partial void LogRequestAborted(ILogger logger, string method, string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception (TraceId={TraceId}, Code={Code}).")]
    private static partial void LogUnhandledException(ILogger logger, string traceId, string? code, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Handled application error (Status={Status}, TraceId={TraceId}, Code={Code}).")]
    private static partial void LogHandledApplicationError(ILogger logger, int? status, string traceId, string? code);
}
