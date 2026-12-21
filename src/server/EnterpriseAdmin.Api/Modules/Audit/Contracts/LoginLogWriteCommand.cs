namespace EnterpriseAdmin.Api.Modules.Audit.Contracts;

public static class LoginEventTypes
{
    public const string LoginSuccess = "LoginSuccess";
    public const string LoginFailure = "LoginFailure";
    public const string AccountLocked = "AccountLocked";
    public const string Logout = "Logout";
    public const string SessionRevoked = "SessionRevoked";
}

public sealed record LoginLogWriteCommand(
    Guid? UserId,
    string UserName,
    string? DisplayName,
    string EventType,
    string? FailureCode,
    string? ClientIp,
    string? UserAgent,
    Guid? SessionId,
    string TraceId);

public interface ILoginLogWriter
{
    Task WriteAsync(LoginLogWriteCommand command, CancellationToken ct = default);
}
