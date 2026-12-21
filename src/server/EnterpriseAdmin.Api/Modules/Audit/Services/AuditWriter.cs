using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Entities;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

public interface IAuditWriter
{
    bool HasRecordedDenial { get; }
    bool HasStagedSuccess { get; }

    void Stage(AuditEventCommand command);

    /// <summary>
    /// Persists an audit event (e.g. authorization denial, CSRF rejection, auth failure)
    /// via an isolated scope/connection so it survives caller transaction rollback or exception throwing.
    /// </summary>
    Task WriteImmediateAsync(AuditEventCommand command, CancellationToken ct = default);
}

/// <summary>
/// Stages audit events in the current AppDbContext so successful business actions commit atomically
/// with their audit trail, and supports an independent persistence channel for security denials/failures.
/// Allowed metadata keys are aggregated from all registered ModuleManifests.
/// </summary>
public sealed class AuditWriter : IAuditWriter
{
    private static readonly JsonSerializerOptions SafeJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static IReadOnlySet<string> AllowedMetadataKeys { get; } = BuildAllowedMetadataKeys();

    private readonly AppDbContext _dbContext;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IHttpContextAccessor? _httpContextAccessor;

    public bool HasRecordedDenial { get; private set; }
    public bool HasStagedSuccess { get; private set; }

    public AuditWriter(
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

    public void Stage(AuditEventCommand command)
    {
        _dbContext.AuditEvents.Add(BuildEvent(command));
        HasStagedSuccess |= string.Equals(command.Outcome, "Success", StringComparison.OrdinalIgnoreCase);
    }

    public async Task WriteImmediateAsync(AuditEventCommand command, CancellationToken ct = default)
    {
        var auditEvent = BuildEvent(command);

        if (_scopeFactory is not null)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var isolatedDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            isolatedDb.AuditEvents.Add(auditEvent);
            await isolatedDb.SaveChangesAsync(ct);
        }
        else
        {
            _dbContext.AuditEvents.Add(auditEvent);
            await _dbContext.SaveChangesAsync(ct);
        }

        HasRecordedDenial |= command.Outcome == "Denied";
    }

    private AuditEvent BuildEvent(AuditEventCommand command)
    {
        string? sanitizedJson = null;
        if (command.Metadata is { Count: > 0 })
        {
            var filtered = command.Metadata
                .Where(kv => AllowedMetadataKeys.Contains(kv.Key) && kv.Value is not null)
                .ToDictionary(kv => kv.Key, kv => kv.Value);

            if (filtered.Count > 0)
            {
                sanitizedJson = Truncate(JsonSerializer.Serialize(filtered, SafeJsonOptions), 4000);
            }
        }

        return new AuditEvent
        {
            Id = Guid.CreateVersion7(),
            ActorId = command.ActorId,
            ActorName = Truncate(command.ActorName, 100) ?? string.Empty,
            Action = Truncate(command.Action, 100) ?? string.Empty,
            ResourceType = Truncate(command.ResourceType, 100) ?? string.Empty,
            ResourceId = Truncate(command.ResourceId, 100),
            Outcome = Truncate(command.Outcome, 32) ?? string.Empty,
            TraceId = Truncate(command.TraceId, 128) ?? string.Empty,
            ClientIp = ClientNetworkHelper.GetClientIp(_httpContextAccessor?.HttpContext),
            MetadataJson = sanitizedJson,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
        };
    }

    private static HashSet<string> BuildAllowedMetadataKeys()
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var manifest in ModuleCatalog.All)
        {
            if (manifest.AuditMetadataKeys is null)
            {
                continue;
            }

            foreach (var key in manifest.AuditMetadataKeys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    keys.Add(key.Trim());
                }
            }
        }

        return keys;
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
