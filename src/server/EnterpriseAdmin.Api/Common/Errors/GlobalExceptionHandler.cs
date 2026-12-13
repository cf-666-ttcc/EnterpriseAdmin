using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Common.Errors;

/// <summary>
/// Maps known domain exceptions, concurrency conflicts, bad HTTP requests, and unexpected errors
/// into RFC 9457 ProblemDetails with stable error codes and traceId.
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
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
            _logger.LogWarning("Response already started; skipping ProblemDetails body for {ExceptionType}.", exception.GetType().Name);
            return false;
        }

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            _logger.LogInformation("Request aborted by client for {Method} {Path}.", httpContext.Request.Method, httpContext.Request.Path);
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var traceId = !string.IsNullOrWhiteSpace(httpContext.TraceIdentifier)
            ? httpContext.TraceIdentifier
            : Activity.Current?.Id ?? Guid.NewGuid().ToString("N");
        var problem = MapException(exception, traceId);

        if (problem.Status >= 500)
        {
            _logger.LogError(exception, "Unhandled exception (TraceId={TraceId}, Code={Code}).", traceId, problem.Extensions["code"]);
        }
        else
        {
            _logger.LogWarning("Handled application error (Status={Status}, TraceId={TraceId}, Code={Code}).",
                problem.Status, traceId, problem.Extensions["code"]);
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
}
