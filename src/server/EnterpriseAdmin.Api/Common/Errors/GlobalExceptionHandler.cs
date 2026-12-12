using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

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

        var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;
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
        httpContext.Response.ContentType = "application/problem+json; charset=utf-8";
        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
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

            DbUpdateConcurrencyException => CreateProblem(
                StatusCodes.Status409Conflict,
                "EXPENSE_VERSION_CONFLICT",
                "申请状态已变更",
                traceId,
                "数据已被其他操作修改，请刷新后重试。"),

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
