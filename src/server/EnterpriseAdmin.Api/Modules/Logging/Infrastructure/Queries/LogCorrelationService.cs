using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging.Api;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Categories;

namespace EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Queries;

/// <summary>
/// Multi-dimensional log correlation engine: aggregates all log categories by
/// TraceId, UserId, SessionId, or ClientIp to produce a unified chronological Timeline
/// and a directed FlowGraph (nodes + edges) showing client -> endpoint -> operation ->
/// policy -> data/permission changes -> outbound HTTP -> exceptions.
/// </summary>
public sealed class LogCorrelationService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    IEnumerable<ILogCategoryHandler> handlers,
    TimeProvider timeProvider)
{
    private const int DefaultWindowDays = 7;
    private const int MaxWindowDays = 31;
    private const int DefaultPerCategoryLimit = 100;
    private const int MaxPerCategoryLimit = 250;

    public async Task<LogCorrelationResultDto> CorrelateAsync(
        Guid actorId,
        LogCorrelationRequest req,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(actorId, LoggingModule.Read), ct);

        var traceId = string.IsNullOrWhiteSpace(req.TraceId) ? null : req.TraceId.Trim();
        var clientIp = string.IsNullOrWhiteSpace(req.ClientIp) ? null : req.ClientIp.Trim();
        var userId = req.UserId;
        var sessionId = req.SessionId;

        if (traceId is null && userId is null && sessionId is null && clientIp is null)
        {
            throw ApiException.BadRequest(
                "CORRELATION_DIMENSION_REQUIRED",
                "请至少指定 TraceId、用户、会话或客户端 IP 之一进行关联分析");
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var toUtc = req.ToUtc ?? now;
        var fromUtc = req.FromUtc ?? toUtc.AddDays(-DefaultWindowDays);
        if (fromUtc > toUtc)
        {
            (fromUtc, toUtc) = (toUtc, fromUtc);
        }
        if ((toUtc - fromUtc).TotalDays > MaxWindowDays)
        {
            fromUtc = toUtc.AddDays(-MaxWindowDays);
        }

        var perCategoryLimit = req.Limit is > 0
            ? Math.Min(req.Limit.Value, MaxPerCategoryLimit)
            : DefaultPerCategoryLimit;

        var filter = new LogCorrelationFilter(traceId, userId, sessionId, clientIp, fromUtc, toUtc, perCategoryLimit);
        var collected = new List<CorrelatedLogItem>();

        foreach (var handler in handlers)
        {
            var items = await handler.QueryCorrelatedAsync(db, filter, ct);
            if (items.Count > 0)
            {
                collected.AddRange(items);
            }
        }

        collected.Sort((a, b) =>
        {
            var cmp = a.TimestampUtc.CompareTo(b.TimestampUtc);
            return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
        });

        var timeline = collected.Select(x => new CorrelationTimelineItemDto(
            x.Id,
            x.Category,
            x.TimestampUtc,
            x.Title,
            x.Summary,
            x.Status,
            x.Severity,
            x.DurationMs,
            x.TraceId,
            x.ActorId,
            x.ActorName,
            x.SessionId,
            x.ClientIp,
            x.IpLocation,
            x.DeviceSummary,
            x.Detail)).ToList();

        var flowGraph = BuildFlowGraph(collected);

        var categoryCounts = collected
            .GroupBy(x => x.Category, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var distinctTraces = collected.Select(x => x.TraceId).Distinct(StringComparer.Ordinal).Count();
        var distinctUsers = collected.Where(x => x.ActorId.HasValue).Select(x => x.ActorId!.Value).Distinct().Count();
        var distinctSessions = collected.Where(x => x.SessionId.HasValue).Select(x => x.SessionId!.Value).Distinct().Count();
        var distinctIps = collected.Where(x => !string.IsNullOrWhiteSpace(x.ClientIp)).Select(x => x.ClientIp!).Distinct(StringComparer.Ordinal).Count();
        var errorCount = collected.Count(x => string.Equals(x.Severity, "Error", StringComparison.OrdinalIgnoreCase));

        var summary = new CorrelationSummaryDto(
            TotalEvents: collected.Count,
            ErrorEvents: errorCount,
            DistinctTraceCount: distinctTraces,
            DistinctUserCount: distinctUsers,
            DistinctSessionCount: distinctSessions,
            DistinctIpCount: distinctIps,
            FirstEventUtc: collected.Count > 0 ? collected[0].TimestampUtc : null,
            LastEventUtc: collected.Count > 0 ? collected[^1].TimestampUtc : null,
            CategoryCounts: categoryCounts);

        return new LogCorrelationResultDto(
            TraceId: traceId,
            UserId: userId,
            SessionId: sessionId,
            ClientIp: clientIp,
            FromUtc: fromUtc,
            ToUtc: toUtc,
            Summary: summary,
            Timeline: timeline,
            FlowGraph: flowGraph);
    }

    private static CorrelationFlowGraphDto BuildFlowGraph(IReadOnlyList<CorrelatedLogItem> items)
    {
        var nodes = new Dictionary<string, FlowNodeAccumulator>(StringComparer.Ordinal);
        var edges = new Dictionary<(string Source, string Target, string Label), FlowEdgeAccumulator>();

        FlowNodeAccumulator EnsureNode(string id, string label, string kind, int layer)
        {
            if (!nodes.TryGetValue(id, out var acc))
            {
                acc = new FlowNodeAccumulator(id, label, kind, layer);
                nodes[id] = acc;
            }
            return acc;
        }

        void AddEdge(string source, string target, string label, bool isError, long? durationMs)
        {
            if (source == target) return;
            var key = (source, target, label);
            if (!edges.TryGetValue(key, out var acc))
            {
                acc = new FlowEdgeAccumulator(source, target, label);
                edges[key] = acc;
            }
            acc.Count++;
            if (isError) acc.ErrorCount++;
            if (durationMs.HasValue)
            {
                acc.TotalDurationMs += durationMs.Value;
                acc.DurationSamples++;
            }
        }

        // Group by TraceId so events inside the same trace connect cleanly along the execution path
        foreach (var traceGroup in items.GroupBy(x => x.TraceId, StringComparer.Ordinal))
        {
            var groupEvents = traceGroup.ToList();
            var sample = groupEvents[0];

            // Layer 0: Client / Actor origin
            var originIp = !string.IsNullOrWhiteSpace(sample.ClientIp) ? sample.ClientIp : "internal";
            var originActor = !string.IsNullOrWhiteSpace(sample.ActorName)
                ? sample.ActorName
                : (sample.ActorId?.ToString()[..8] ?? "匿名/系统");
            var originId = $"client:{originActor}@{originIp}";
            var originLabel = !string.IsNullOrWhiteSpace(sample.IpLocation)
                ? $"{originActor} ({originIp} · {sample.IpLocation})"
                : $"{originActor} ({originIp})";
            var originNode = EnsureNode(originId, originLabel, "Client", 0);
            originNode.EventCount++;

            // Identify primary entry (Endpoint or Auth) and primary Operation inside this trace
            var endpointItem = groupEvents.FirstOrDefault(x => x.TargetNodeKind == "Endpoint");
            var authItem = groupEvents.FirstOrDefault(x => x.TargetNodeKind == "Auth");
            var operationItem = groupEvents.FirstOrDefault(x => x.TargetNodeKind == "Operation");

            string currentAnchor = originId;

            if (endpointItem?.TargetNodeKey is not null)
            {
                var isErr = endpointItem.Severity == "Error";
                var node = EnsureNode(endpointItem.TargetNodeKey, endpointItem.TargetNodeLabel!, "Endpoint", 1);
                node.EventCount++;
                if (isErr) node.ErrorCount++;
                AddEdge(currentAnchor, endpointItem.TargetNodeKey, endpointItem.EdgeLabel ?? "HTTP", isErr, endpointItem.DurationMs);
                currentAnchor = endpointItem.TargetNodeKey;
            }
            else if (authItem?.TargetNodeKey is not null)
            {
                var isErr = authItem.Severity != "Info";
                var node = EnsureNode(authItem.TargetNodeKey, authItem.TargetNodeLabel!, "Auth", 1);
                node.EventCount++;
                if (isErr) node.ErrorCount++;
                AddEdge(currentAnchor, authItem.TargetNodeKey, authItem.EdgeLabel ?? "Auth", isErr, null);
                currentAnchor = authItem.TargetNodeKey;
            }

            if (operationItem?.TargetNodeKey is not null)
            {
                var isErr = operationItem.Severity == "Error";
                var node = EnsureNode(operationItem.TargetNodeKey, operationItem.TargetNodeLabel!, "Operation", 2);
                node.EventCount++;
                if (isErr) node.ErrorCount++;
                AddEdge(currentAnchor, operationItem.TargetNodeKey, operationItem.EdgeLabel ?? "Execute", isErr, operationItem.DurationMs);
                currentAnchor = operationItem.TargetNodeKey;
            }

            // Connect downstream policy hits, data changes, permission changes, outbound HTTP, exceptions, and auth
            foreach (var ev in groupEvents)
            {
                if (ev.TargetNodeKey is null || ev == endpointItem || ev == operationItem || (endpointItem is null && ev == authItem))
                {
                    continue;
                }

                var layer = ev.TargetNodeKind switch
                {
                    "Policy" => 2,
                    "Auth" => 2,
                    "Entity" => 3,
                    "Permission" => 3,
                    "Outbound" => 3,
                    "SystemEvent" => 3,
                    "Exception" => 4,
                    _ => 3
                };

                var isErr = ev.Severity == "Error" || ev.Status == "Deny" || ev.Status == "Failed";
                var node = EnsureNode(ev.TargetNodeKey, ev.TargetNodeLabel ?? ev.Title, ev.TargetNodeKind ?? "Event", layer);
                node.EventCount++;
                if (isErr) node.ErrorCount++;
                AddEdge(currentAnchor, ev.TargetNodeKey, ev.EdgeLabel ?? ev.Category, isErr, ev.DurationMs);
            }
        }

        var nodeDtos = nodes.Values
            .OrderBy(n => n.Layer)
            .ThenByDescending(n => n.EventCount)
            .ThenBy(n => n.Id, StringComparer.Ordinal)
            .Select(n => new CorrelationFlowNodeDto(n.Id, n.Label, n.Kind, n.Layer, n.EventCount, n.ErrorCount))
            .ToList();

        var edgeDtos = edges.Values
            .OrderByDescending(e => e.Count)
            .Select(e => new CorrelationFlowEdgeDto(
                $"{e.Source}->{e.Target}:{e.Label}",
                e.Source,
                e.Target,
                e.Label,
                e.Count,
                e.ErrorCount,
                e.DurationSamples > 0 ? e.TotalDurationMs / e.DurationSamples : null))
            .ToList();

        return new CorrelationFlowGraphDto(nodeDtos, edgeDtos);
    }

    private sealed class FlowNodeAccumulator(string id, string label, string kind, int layer)
    {
        public string Id { get; } = id;
        public string Label { get; } = label;
        public string Kind { get; } = kind;
        public int Layer { get; } = layer;
        public int EventCount { get; set; }
        public int ErrorCount { get; set; }
    }

    private sealed class FlowEdgeAccumulator(string source, string target, string label)
    {
        public string Source { get; } = source;
        public string Target { get; } = target;
        public string Label { get; } = label;
        public int Count { get; set; }
        public int ErrorCount { get; set; }
        public long TotalDurationMs { get; set; }
        public int DurationSamples { get; set; }
    }
}
