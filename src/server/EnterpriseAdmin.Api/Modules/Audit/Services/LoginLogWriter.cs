using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Auth.Services;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

public static class LoginEventTypes
{
    public const string LoginSuccess = "LoginSuccess";
    public const string LoginFailure = "LoginFailure";
    public const string AccountLocked = "AccountLocked";
    public const string Logout = "Logout";
    public const string SessionRevoked = "SessionRevoked";
}

public interface ILoginLogWriter
{
    Task WriteAsync(
        Guid? userId,
        string userName,
        string? displayName,
        string eventType,
        string? failureCode,
        string? clientIp,
        string? userAgent,
        Guid? sessionId,
        string traceId,
        CancellationToken ct = default);
}

/// <summary>
/// Persists login/logout/session-revocation records via an isolated scope so failed login entries
/// survive caller transaction rollbacks and exception flows.
/// </summary>
public sealed class LoginLogWriter : ILoginLogWriter
{
    private readonly AppDbContext _dbContext;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IHttpContextAccessor? _httpContextAccessor;

    public LoginLogWriter(
        AppDbContext dbContext,
        IServiceScopeFactory? scopeFactory = null,
        TimeProvider? timeProvider = null,
        IHttpContextAccessor? httpContextAccessor = null)
    {
        _dbContext = dbContext;
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task WriteAsync(
        Guid? userId,
        string userName,
        string? displayName,
        string eventType,
        string? failureCode,
        string? clientIp,
        string? userAgent,
        Guid? sessionId,
        string traceId,
        CancellationToken ct = default)
    {
        var resolvedIp = clientIp ?? ClientNetworkHelper.GetClientIp(_httpContextAccessor?.HttpContext);
        var resolvedUa = userAgent ?? _httpContextAccessor?.HttpContext?.Request.Headers.UserAgent.ToString();
        var parsedUa = UserAgentParser.Parse(resolvedUa);

        var entry = new LoginLog
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            UserName = Truncate(userName, 100) ?? string.Empty,
            DisplayName = Truncate(displayName, 100),
            EventType = Truncate(eventType, 32) ?? LoginEventTypes.LoginFailure,
            FailureCode = Truncate(failureCode, 64),
            ClientIp = Truncate(resolvedIp, 64),
            UserAgent = Truncate(resolvedUa, 512),
            Browser = parsedUa.Browser,
            OperatingSystem = parsedUa.OperatingSystem,
            SessionId = sessionId,
            TraceId = Truncate(traceId, 128) ?? string.Empty,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
        };

        if (_scopeFactory is not null)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var isolatedDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            isolatedDb.LoginLogs.Add(entry);
            await isolatedDb.SaveChangesAsync(ct);
        }
        else
        {
            _dbContext.LoginLogs.Add(entry);
            await _dbContext.SaveChangesAsync(ct);
        }
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }
        return value[..maxLength];
    }
}
