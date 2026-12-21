using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Entities;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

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

    public async Task WriteAsync(LoginLogWriteCommand command, CancellationToken ct = default)
    {
        var resolvedIp = command.ClientIp ?? ClientNetworkHelper.GetClientIp(_httpContextAccessor?.HttpContext);
        var resolvedUa = command.UserAgent ?? _httpContextAccessor?.HttpContext?.Request.Headers.UserAgent.ToString();
        var parsedUa = UserAgentParser.Parse(resolvedUa);

        var entry = new LoginLog
        {
            Id = Guid.CreateVersion7(),
            UserId = command.UserId,
            UserName = Truncate(command.UserName, 100) ?? string.Empty,
            DisplayName = Truncate(command.DisplayName, 100),
            EventType = Truncate(command.EventType, 32) ?? LoginEventTypes.LoginFailure,
            FailureCode = Truncate(command.FailureCode, 64),
            ClientIp = Truncate(resolvedIp, 64),
            UserAgent = Truncate(resolvedUa, 512),
            Browser = parsedUa.Browser,
            OperatingSystem = parsedUa.OperatingSystem,
            SessionId = command.SessionId,
            TraceId = Truncate(command.TraceId, 128) ?? string.Empty,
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
