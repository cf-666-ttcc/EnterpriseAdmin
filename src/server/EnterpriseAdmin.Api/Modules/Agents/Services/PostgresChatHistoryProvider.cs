using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

/// <summary>
/// Single-source PostgreSQL <see cref="ChatHistoryProvider"/> aligned with official
/// Agent_Step04_3rdPartyChatHistoryStorage and Agent_Step19_InFunctionLoopCheckpointing.
/// Keeps <see cref="AgentSession.StateBag"/> lightweight (stores only a sessionId pointer)
/// while persisting every service call incrementally into <c>agent_session_history_items</c>.
/// Supports branch-isolated history replay via <c>TurnId</c> ancestry filtering so Reload / Edit
/// branches never leak abandoned sibling turns into the model context.
/// </summary>
public sealed class PostgresChatHistoryProvider : ChatHistoryProvider
{
    public const string ProviderStateKey = "EnterpriseAdmin.PostgresChatHistory.v1";
    private const string LegacyInMemoryStateKey = "InMemoryChatHistoryProvider";

    private readonly AppDbContext _db;
    private readonly Guid _sessionId;
    private readonly TimeProvider _clock;
    private readonly int _maxWindowMessages;
    private readonly Guid? _currentTurnId;
    private readonly IReadOnlySet<Guid>? _allowedAncestorTurnIds;
    private readonly DateTime? _legacyCutoffUtc;
    private readonly bool _skipLegacyNullTurnItems;
    private readonly ProviderSessionState<State> _sessionState;
    private readonly IReadOnlyList<string> _stateKeys = [ProviderStateKey];

    public PostgresChatHistoryProvider(
        AppDbContext db,
        Guid sessionId,
        TimeProvider clock,
        int maxWindowMessages = 200,
        Guid? currentTurnId = null,
        IReadOnlySet<Guid>? allowedAncestorTurnIds = null,
        DateTime? legacyCutoffUtc = null,
        bool skipLegacyNullTurnItems = false)
        : base(storeInputRequestMessageFilter: static messages =>
            messages.Where(m =>
            {
                var sourceType = m.GetAgentRequestMessageSourceType();
                return sourceType != AgentRequestMessageSourceType.ChatHistory
                    && sourceType != AgentRequestMessageSourceType.AIContextProvider;
            }))
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clock);

        _db = db;
        _sessionId = sessionId;
        _clock = clock;
        _maxWindowMessages = Math.Clamp(maxWindowMessages, 20, 1000);
        _currentTurnId = currentTurnId;
        _allowedAncestorTurnIds = allowedAncestorTurnIds;
        _legacyCutoffUtc = legacyCutoffUtc;
        _skipLegacyNullTurnItems = skipLegacyNullTurnItems;
        _sessionState = new ProviderSessionState<State>(
            _ => new State(sessionId),
            ProviderStateKey);
    }

    public override IReadOnlyList<string> StateKeys => _stateKeys;

    protected override async ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        var state = _sessionState.GetOrInitializeState(context.Session);
        var effectiveSessionId = state.SessionId == Guid.Empty ? _sessionId : state.SessionId;

        IQueryable<AgentSessionHistoryItemRecord> query = _db.AgentSessionHistoryItems.AsNoTracking()
            .Where(x => x.SessionId == effectiveSessionId);

        if (_allowedAncestorTurnIds is not null)
        {
            var effectiveTurnIds = new HashSet<Guid>(_allowedAncestorTurnIds);
            if (_currentTurnId.HasValue)
            {
                effectiveTurnIds.Add(_currentTurnId.Value);
            }

            if (_skipLegacyNullTurnItems)
            {
                query = effectiveTurnIds.Count > 0
                    ? query.Where(x => x.TurnId.HasValue && effectiveTurnIds.Contains(x.TurnId.Value))
                    : query.Where(_ => false);
            }
            else if (_legacyCutoffUtc.HasValue)
            {
                var cutoff = _legacyCutoffUtc.Value;
                query = effectiveTurnIds.Count > 0
                    ? query.Where(x =>
                        (x.TurnId.HasValue && effectiveTurnIds.Contains(x.TurnId.Value))
                        || (!x.TurnId.HasValue && x.CreatedAtUtc <= cutoff))
                    : query.Where(x => !x.TurnId.HasValue && x.CreatedAtUtc <= cutoff);
            }
            else
            {
                query = effectiveTurnIds.Count > 0
                    ? query.Where(x => !x.TurnId.HasValue || effectiveTurnIds.Contains(x.TurnId.Value))
                    : query.Where(x => !x.TurnId.HasValue);
            }
        }

        var rows = await query
            .OrderByDescending(x => x.Sequence)
            .Take(_maxWindowMessages)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (rows.Count == 0)
        {
            return [];
        }

        rows.Reverse();
        var messages = new List<ChatMessage>(rows.Count);
        foreach (var row in rows)
        {
            var msg = JsonSerializer.Deserialize<ChatMessage>(row.SerializedMessageJson, AIJsonUtilities.DefaultOptions);
            if (msg is not null)
            {
                messages.Add(msg);
            }
        }

        return messages;
    }

    protected override async ValueTask StoreChatHistoryAsync(
        InvokedContext context,
        CancellationToken cancellationToken = default)
    {
        var state = _sessionState.GetOrInitializeState(context.Session);
        var effectiveSessionId = state.SessionId == Guid.Empty ? _sessionId : state.SessionId;

        var newMessages = (context.RequestMessages ?? [])
            .Concat(context.ResponseMessages ?? [])
            .ToList();

        if (newMessages.Count == 0)
        {
            return;
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var maxSeq = await _db.AgentSessionHistoryItems.AsNoTracking()
                .Where(x => x.SessionId == effectiveSessionId)
                .Select(x => (int?)x.Sequence)
                .MaxAsync(cancellationToken)
                .ConfigureAwait(false) ?? 0;

            var nowUtc = _clock.GetUtcNow().UtcDateTime;
            var nextSeq = maxSeq;
            var staged = new List<AgentSessionHistoryItemRecord>(newMessages.Count);
            foreach (var msg in newMessages)
            {
                nextSeq++;
                var row = new AgentSessionHistoryItemRecord
                {
                    Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
                    SessionId = effectiveSessionId,
                    TurnId = _currentTurnId,
                    Sequence = nextSeq,
                    Role = msg.Role.Value,
                    SerializedMessageJson = JsonSerializer.Serialize(msg, AIJsonUtilities.DefaultOptions),
                    CreatedAtUtc = nowUtc
                };
                staged.Add(row);
                _db.AgentSessionHistoryItems.Add(row);
            }

            try
            {
                await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (DbUpdateException ex) when (attempt < 2
                && (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation }
                    || ex.InnerException?.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) == true))
            {
                foreach (var row in staged)
                {
                    _db.Entry(row).State = EntityState.Detached;
                }
            }
        }
    }

    /// <summary>
    /// Transparent one-time migration for legacy sessions whose history was previously embedded
    /// inside <c>agent_sessions.SessionStateJson</c> under <c>InMemoryChatHistoryProvider</c>.
    /// Imports messages into <c>agent_session_history_items</c> and strips the legacy blob from StateBag.
    /// </summary>
    public static async Task<JsonElement> MigrateLegacyInMemoryHistoryIfNeededAsync(
        AppDbContext db,
        Guid sessionId,
        JsonElement normalizedSessionState,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (normalizedSessionState.ValueKind != JsonValueKind.Object
            || !normalizedSessionState.TryGetProperty("stateBag", out var stateBagEl)
            || stateBagEl.ValueKind != JsonValueKind.Object
            || !stateBagEl.TryGetProperty(LegacyInMemoryStateKey, out var legacyProviderEl)
            || legacyProviderEl.ValueKind != JsonValueKind.Object
            || !legacyProviderEl.TryGetProperty("messages", out var legacyMessagesEl)
            || legacyMessagesEl.ValueKind != JsonValueKind.Array)
        {
            return normalizedSessionState;
        }

        var alreadyHasRows = await db.AgentSessionHistoryItems.AsNoTracking()
            .AnyAsync(x => x.SessionId == sessionId, ct)
            .ConfigureAwait(false);

        if (!alreadyHasRows)
        {
            var legacyMessages = JsonSerializer.Deserialize<List<ChatMessage>>(
                legacyMessagesEl.GetRawText(),
                AIJsonUtilities.DefaultOptions);

            if (legacyMessages is { Count: > 0 })
            {
                var nowUtc = clock.GetUtcNow().UtcDateTime;
                var seq = 0;
                foreach (var msg in legacyMessages)
                {
                    seq++;
                    db.AgentSessionHistoryItems.Add(new AgentSessionHistoryItemRecord
                    {
                        Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
                        SessionId = sessionId,
                        Sequence = seq,
                        Role = msg.Role.Value,
                        SerializedMessageJson = JsonSerializer.Serialize(msg, AIJsonUtilities.DefaultOptions),
                        CreatedAtUtc = nowUtc
                    });
                }

                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        }

        var rootNode = JsonNode.Parse(normalizedSessionState.GetRawText()) as JsonObject;
        if (rootNode?["stateBag"] is JsonObject bagObj)
        {
            bagObj.Remove(LegacyInMemoryStateKey);
            using var cleanedDoc = JsonDocument.Parse(rootNode.ToJsonString());
            return cleanedDoc.RootElement.Clone();
        }

        return normalizedSessionState;
    }

    public sealed class State
    {
        public State()
        {
        }

        public State(Guid sessionId)
        {
            SessionId = sessionId;
        }

        [JsonPropertyName("sessionId")]
        public Guid SessionId { get; set; }
    }
}
