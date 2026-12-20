using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

public interface IAuditWriter
{
    bool HasRecordedDenial { get; }
    bool HasRecordedInCurrentScope => false;

    void Stage(
        Guid? actorId,
        string actorName,
        string action,
        string resourceType,
        string? resourceId,
        string outcome,
        string traceId,
        IDictionary<string, object?>? metadata = null);

    /// <summary>
    /// Persists an audit event (e.g. authorization denial, CSRF rejection, auth failure)
    /// via an isolated scope/connection so it survives caller transaction rollback or exception throwing.
    /// </summary>
    Task WriteImmediateAsync(
        Guid? actorId,
        string actorName,
        string action,
        string resourceType,
        string? resourceId,
        string outcome,
        string traceId,
        IDictionary<string, object?>? metadata = null,
        CancellationToken ct = default);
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
    public bool HasRecordedInCurrentScope { get; private set; }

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

    public void Stage(
        Guid? actorId,
        string actorName,
        string action,
        string resourceType,
        string? resourceId,
        string outcome,
        string traceId,
        IDictionary<string, object?>? metadata = null)
    {
        HasRecordedInCurrentScope = true;
        _dbContext.AuditEvents.Add(BuildEvent(actorId, actorName, action, resourceType, resourceId, outcome, traceId, metadata));
    }

    public async Task WriteImmediateAsync(
        Guid? actorId,
        string actorName,
        string action,
        string resourceType,
        string? resourceId,
        string outcome,
        string traceId,
        IDictionary<string, object?>? metadata = null,
        CancellationToken ct = default)
    {
        var auditEvent = BuildEvent(actorId, actorName, action, resourceType, resourceId, outcome, traceId, metadata);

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

        HasRecordedInCurrentScope = true;
        HasRecordedDenial |= outcome == "Denied";
    }

    private AuditEvent BuildEvent(
        Guid? actorId,
        string actorName,
        string action,
        string resourceType,
        string? resourceId,
        string outcome,
        string traceId,
        IDictionary<string, object?>? metadata)
    {
        string? sanitizedJson = null;
        if (metadata is { Count: > 0 })
        {
            var filtered = metadata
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
            ActorId = actorId,
            ActorName = Truncate(actorName, 100) ?? string.Empty,
            Action = Truncate(action, 100) ?? string.Empty,
            ResourceType = Truncate(resourceType, 100) ?? string.Empty,
            ResourceId = Truncate(resourceId, 100),
            Outcome = Truncate(outcome, 32) ?? string.Empty,
            TraceId = Truncate(traceId, 128) ?? string.Empty,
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
