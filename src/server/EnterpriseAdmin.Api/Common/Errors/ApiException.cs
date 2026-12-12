namespace EnterpriseAdmin.Api.Common.Errors;

/// <summary>
/// Represents an expected application or domain error that maps to an RFC 9457 ProblemDetails response.
/// </summary>
public class ApiException : Exception
{
    public int StatusCode { get; }
    public string Code { get; }
    public string Title { get; }
    public IDictionary<string, string[]>? Errors { get; }

    public ApiException(
        int statusCode,
        string code,
        string title,
        string? detail = null,
        IDictionary<string, string[]>? errors = null)
        : base(detail ?? title)
    {
        StatusCode = statusCode;
        Code = code;
        Title = title;
        Errors = errors;
    }

    public static ApiException BadRequest(string code, string title, IDictionary<string, string[]>? errors = null, string? detail = null) =>
        new(StatusCodes.Status400BadRequest, code, title, detail, errors);

    public static ApiException Unauthorized(string code = "UNAUTHORIZED", string title = "未登录或会话已失效") =>
        new(StatusCodes.Status401Unauthorized, code, title);

    public static ApiException Forbidden(string code = "FORBIDDEN", string title = "无权执行此操作") =>
        new(StatusCodes.Status403Forbidden, code, title);

    public static ApiException NotFound(string code = "RESOURCE_NOT_FOUND", string title = "资源不存在或无权访问") =>
        new(StatusCodes.Status404NotFound, code, title);

    public static ApiException Conflict(string code, string title, string? detail = null) =>
        new(StatusCodes.Status409Conflict, code, title, detail);
}
