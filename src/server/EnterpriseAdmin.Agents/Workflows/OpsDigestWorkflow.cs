using System.Diagnostics;
using System.Text;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace EnterpriseAdmin.Agents.Workflows;

public sealed record OpsDigestStageTrace(
    string Stage,
    string ExecutorId,
    long DurationMs,
    string SummaryPreview);

public sealed record OpsDigestWorkflowResult(
    string ReportMarkdown,
    IReadOnlyList<OpsDigestStageTrace> Stages,
    long TotalInputTokens,
    long TotalOutputTokens,
    long TotalDurationMs);

/// <summary>
/// 3-stage read-only sequential multi-agent workflow (Collector -> Analyst -> Reviewer)
/// powered by GA Microsoft.Agents.AI.Workflows (AgentWorkflowBuilder.BuildSequential).
/// </summary>
public static class OpsDigestWorkflow
{
    public const string WorkflowName = "ops-daily-health-digest";

    private const string CollectorInstructions =
        "你是系统巡检数据采集员（ops-collector）。仅允许调用提供的只读诊断工具，全面收集：" +
        "1) 当前系统运行概况（数据库、文件存储、API 5xx/4xx/P95、后台任务队列）；" +
        "2) 活跃与已确认告警列表；" +
        "3) 近期失败的后台任务及定时任务配置状态；" +
        "4) 近期异常或拒绝的审计事件（若工具可用）；" +
        "5) 缓存命中率与模块状态（若工具可用）。" +
        "按清晰条目整理所有真实返回的数字、ID 与 TraceId，严禁臆测或给出未经证实的结论。";

    private const string AnalystInstructions =
        "你是系统运维分析专家（ops-analyst）。基于前序采集员输出的真实数据，生成简体中文 Markdown 巡检日报草稿：" +
        "必须包含：## 总体健康评级（健康/关注/高风险）、## 关键指标与告警分析、## 异常任务与审计风险、## 优先处置建议。" +
        "严格区分 NotCollected/NoTraffic/IsStale 与真实故障；区分 4xx 与 5xx。";

    private const string ReviewerInstructions =
        "你是巡检报告审校专家（ops-reviewer）。逐条核对分析专家草稿中的每个指标数字、告警 ID、TraceId 与结论，" +
        "确保全部有前序采集员工具输出支撑；删除或修正任何缺乏依据的推测，并在末尾附 ## 信息缺口与审校说明（如无则注明“核验通过”）。" +
        "直接输出最终修订后的完整简体中文 Markdown 巡检报告正文，不要输出多余开场白。";

    public static async Task<OpsDigestWorkflowResult> RunAsync(
        IChatClient chatClient,
        IAgentUserContext userContext,
        IReadOnlyList<AITool> readOnlyTools,
        string prompt,
        double? temperature = null,
        int? maxOutputTokens = null,
        int maxToolRounds = 8,
        ILoggerFactory? loggerFactory = null,
        IServiceProvider? services = null,
        TimeProvider? timeProvider = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(chatClient);
        ArgumentNullException.ThrowIfNull(userContext);
        ArgumentNullException.ThrowIfNull(readOnlyTools);

        var totalSw = Stopwatch.StartNew();

        var collector = EnterpriseAgentFactory.CreateAgent(
            chatClient,
            userContext,
            new EnterpriseAgentCreationOptions(
                Name: "ops-collector",
                Description: "Read-only operational telemetry and audit collector.",
                Instructions: CollectorInstructions,
                Tools: readOnlyTools,
                Temperature: Math.Min(temperature ?? 0.2, 0.2),
                MaxOutputTokens: Math.Min(maxOutputTokens ?? 2048, 2048),
                MaxToolRounds: Math.Clamp(maxToolRounds, 2, 10),
                SkillsDirectory: Path.Combine(AppContext.BaseDirectory, "__no_file_skills__"),
                EnableOpenTelemetry: true),
            loggerFactory,
            services,
            timeProvider);

        var analyst = EnterpriseAgentFactory.CreateAgent(
            chatClient,
            userContext,
            new EnterpriseAgentCreationOptions(
                Name: "ops-analyst",
                Description: "Operational risk analyst producing draft digest markdown.",
                Instructions: AnalystInstructions,
                Tools: [],
                Temperature: Math.Min(temperature ?? 0.2, 0.3),
                MaxOutputTokens: Math.Min(maxOutputTokens ?? 2048, 3072),
                SkillsDirectory: Path.Combine(AppContext.BaseDirectory, "__no_file_skills__"),
                EnableOpenTelemetry: true),
            loggerFactory,
            services,
            timeProvider);

        var reviewer = EnterpriseAgentFactory.CreateAgent(
            chatClient,
            userContext,
            new EnterpriseAgentCreationOptions(
                Name: "ops-reviewer",
                Description: "Evidence verifier reviewing draft digest against collected tool outputs.",
                Instructions: ReviewerInstructions,
                Tools: [],
                Temperature: 0.1,
                MaxOutputTokens: Math.Min(maxOutputTokens ?? 2048, 3072),
                SkillsDirectory: Path.Combine(AppContext.BaseDirectory, "__no_file_skills__"),
                EnableOpenTelemetry: true),
            loggerFactory,
            services,
            timeProvider);

        var workflow = AgentWorkflowBuilder.BuildSequential(
            workflowName: WorkflowName,
            agents: [collector, analyst, reviewer]);

        var stageTexts = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        var stageOrder = new List<string>();
        var stageDurations = new Dictionary<string, Stopwatch>(StringComparer.Ordinal);
        string? currentExecutor = null;
        string? finalReport = null;
        long totalInputTokens = 0;
        long totalOutputTokens = 0;

        await using StreamingRun run = await InProcessExecution.RunStreamingAsync(
            workflow,
            new List<ChatMessage> { new(ChatRole.User, prompt) },
            cancellationToken: ct).ConfigureAwait(false);
        await run.TrySendMessageAsync(new TurnToken(emitEvents: true)).ConfigureAwait(false);

        await foreach (WorkflowEvent evt in run.WatchStreamAsync(ct).ConfigureAwait(false))
        {
            switch (evt)
            {
                case AgentResponseUpdateEvent updateEvent:
                {
                    var execId = updateEvent.ExecutorId;
                    if (!string.Equals(execId, currentExecutor, StringComparison.Ordinal))
                    {
                        if (currentExecutor is not null && stageDurations.TryGetValue(currentExecutor, out var prevSw))
                        {
                            prevSw.Stop();
                        }

                        currentExecutor = execId;
                        if (!stageTexts.ContainsKey(execId))
                        {
                            stageTexts[execId] = new StringBuilder();
                            stageOrder.Add(execId);
                            stageDurations[execId] = Stopwatch.StartNew();
                        }
                    }

                    if (!string.IsNullOrEmpty(updateEvent.Update.Text))
                    {
                        stageTexts[execId].Append(updateEvent.Update.Text);
                    }

                    foreach (var usage in updateEvent.Update.Contents.OfType<UsageContent>())
                    {
                        totalInputTokens += usage.Details.InputTokenCount ?? 0L;
                        totalOutputTokens += usage.Details.OutputTokenCount ?? 0L;
                    }

                    break;
                }

                case WorkflowOutputEvent output:
                {
                    var messages = output.As<List<ChatMessage>>();
                    var lastAssistant = messages?.LastOrDefault(m => m.Role == ChatRole.Assistant && !string.IsNullOrWhiteSpace(m.Text));
                    if (lastAssistant is not null)
                    {
                        finalReport = lastAssistant.Text;
                    }
                    break;
                }

                case ExecutorFailedEvent failed:
                    throw new InvalidOperationException(
                        $"Workflow executor '{failed.ExecutorId}' failed: {failed.Data?.Message ?? "unknown error"}");

                case WorkflowErrorEvent err:
                    throw new InvalidOperationException(
                        $"Workflow '{WorkflowName}' failed: {err.Exception?.Message ?? "unknown error"}",
                        err.Exception);
            }
        }

        totalSw.Stop();
        if (currentExecutor is not null && stageDurations.TryGetValue(currentExecutor, out var activeSw))
        {
            activeSw.Stop();
        }

        var stages = stageOrder.Select((execId, idx) =>
        {
            var text = stageTexts[execId].ToString().Trim();
            var label = idx switch
            {
                0 => "collect",
                1 => "analyze",
                2 => "review",
                _ => $"stage-{idx + 1}"
            };
            return new OpsDigestStageTrace(
                Stage: label,
                ExecutorId: execId,
                DurationMs: stageDurations.TryGetValue(execId, out var sw) ? sw.ElapsedMilliseconds : 0,
                SummaryPreview: Truncate(text, 600));
        }).ToList();

        var reportText = finalReport;
        if (string.IsNullOrWhiteSpace(reportText) && stageOrder.Count > 0)
        {
            reportText = stageTexts[stageOrder[^1]].ToString();
        }

        return new OpsDigestWorkflowResult(
            ReportMarkdown: (reportText ?? string.Empty).Trim(),
            Stages: stages,
            TotalInputTokens: totalInputTokens,
            TotalOutputTokens: totalOutputTokens,
            TotalDurationMs: totalSw.ElapsedMilliseconds);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : $"{value[..maxLength]}...";
}
