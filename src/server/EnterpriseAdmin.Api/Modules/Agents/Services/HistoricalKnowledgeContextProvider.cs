using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Diagnostics;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.Monitoring;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

/// <summary>
/// Lightweight keyword-based RAG provider over completed historical alert diagnoses
/// (no external vector store or embedding gateway required).
/// Strictly enforces monitoring.read permission before exposing past incidents.
/// </summary>
public sealed class HistoricalKnowledgeContextProvider(
    AppDbContext db,
    IAgentUserContext userContext) : AIContextProvider
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    protected override ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        if (!userContext.HasPermission(MonitoringModule.Read))
        {
            return ValueTask.FromResult(new AIContext());
        }

        var tool = AIFunctionFactory.Create(
            async (
                [Description("Keywords such as rule key, metric name, error pattern, or root-cause terms.")] string? keyword,
                [Description("Maximum historical diagnoses to return (1 to 10, default 5).")] int limit,
                CancellationToken ct) =>
            {
                var clamped = Math.Clamp(limit <= 0 ? 5 : limit, 1, 10);
                var rawTerm = keyword?.Trim() ?? string.Empty;
                var terms = rawTerm
                    .Split([' ', ',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(t => t.Length >= 2)
                    .Take(5)
                    .ToList();

                var recent = await db.AgentAlertDiagnoses.AsNoTracking()
                    .Where(d => d.Status == AgentAlertDiagnosisStatus.Succeeded)
                    .OrderByDescending(d => d.CompletedAtUtc ?? d.CreatedAtUtc)
                    .Take(80)
                    .ToListAsync(ct);

                var incidentIds = recent.Select(d => d.AlertIncidentId).Distinct().ToList();
                var incidentLookup = await db.AlertIncidents.AsNoTracking()
                    .Where(i => incidentIds.Contains(i.Id))
                    .Select(i => new { i.Id, i.RuleKey, i.RuleName, i.Severity, i.Scope })
                    .ToDictionaryAsync(i => i.Id, ct);

                var ranked = recent
                    .Select(d =>
                    {
                        incidentLookup.TryGetValue(d.AlertIncidentId, out var inc);
                        var haystack = $"{inc?.RuleKey} {inc?.RuleName} {inc?.Scope} {d.Summary} {d.ProbableRootCause} {d.ReportJson}";
                        var score = terms.Count == 0
                            ? 1
                            : terms.Count(term => haystack.Contains(term, StringComparison.OrdinalIgnoreCase));
                        return (Diagnosis: d, Incident: inc, Score: score);
                    })
                    .Where(x => x.Score > 0)
                    .OrderByDescending(x => x.Score)
                    .ThenByDescending(x => x.Diagnosis.CompletedAtUtc ?? x.Diagnosis.CreatedAtUtc)
                    .Take(clamped)
                    .Select(x =>
                    {
                        OpsAlertDiagnosisReport? parsed = null;
                        if (!string.IsNullOrWhiteSpace(x.Diagnosis.ReportJson))
                        {
                            parsed = JsonSerializer.Deserialize<OpsAlertDiagnosisReport>(x.Diagnosis.ReportJson, CompactJson);
                        }

                        return new
                        {
                            DiagnosisId = x.Diagnosis.Id,
                            x.Diagnosis.AlertIncidentId,
                            RuleKey = x.Incident?.RuleKey,
                            RuleName = x.Incident?.RuleName,
                            Severity = x.Incident?.Severity,
                            x.Diagnosis.Confidence,
                            x.Diagnosis.Summary,
                            x.Diagnosis.ProbableRootCause,
                            RecommendedActions = parsed?.RecommendedActions ?? [],
                            x.Diagnosis.CompletedAtUtc,
                            MatchScore = x.Score
                        };
                    })
                    .ToList();

                return JsonSerializer.Serialize(new
                {
                    TotalMatched = ranked.Count,
                    Items = ranked
                }, CompactJson);
            },
            name: "search_historical_diagnoses",
            description: "Searches previously completed AI alert root-cause diagnoses by keyword/ruleKey to cite similar past incidents and verified mitigations.");

        return ValueTask.FromResult(new AIContext
        {
            Instructions =
                "## Historical Incident Knowledge (RAG)\n" +
                "When investigating an alert or recurring anomaly, call `search_historical_diagnoses` to recall similar past root-cause reports and cite their `diagnosisId` / `alertIncidentId` when relevant.",
            Tools = [tool]
        });
    }
}
