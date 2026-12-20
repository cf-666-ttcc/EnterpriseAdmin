using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.System.Contracts;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

internal sealed class DataRetentionRecurringHandler(IDataRetentionMaintenance retention) : IRecurringTaskHandler
{
    public RecurringTaskTemplateDescriptor Descriptor { get; } = new(
        TemplateKey: DataRetentionContract.TemplateKey,
        DisplayName: "系统数据保留清理",
        Description: "按系统参数【数据保留】分组配置的天数，分批清理过期审计日志、登录日志、失效会话、已读通知、任务执行记录与已解决告警。",
        DefaultCron: "0 3 * * *",
        DefaultPayloadJson: "{}",
        OwnerModuleKey: "system",
        IsBuiltInDefault: true,
        DefaultTaskKey: DataRetentionContract.TemplateKey,
        DefaultTaskName: "系统数据保留自动清理");

    public Task ExecuteAsync(RecurringTaskExecutionContext context, CancellationToken ct)
    {
        var force = false;
        if (!string.IsNullOrWhiteSpace(context.PayloadJson))
        {
            using var doc = JsonDocument.Parse(context.PayloadJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("force", out var forceProp)
                && forceProp.ValueKind == JsonValueKind.True)
            {
                force = true;
            }
        }

        return retention.RunScheduledCleanupAsync(
            force,
            $"recurring:{context.TaskKey}:{context.TaskId:N}",
            ct);
    }
}
