using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed class RecurringJobsRegistrar(
    IServiceScopeFactory scopeFactory,
    IOptions<HangfireOptions> hangfireOptions) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!hangfireOptions.Value.EnableServer)
        {
            return;
        }

        await ReconcileAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task ReconcileAsync(CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (db.Database.IsRelational())
        {
            if (!await db.Database.CanConnectAsync(ct))
            {
                return;
            }

            if ((await db.Database.GetPendingMigrationsAsync(ct)).Any())
            {
                return;
            }
        }

        var recurringJobs = scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
        var handlers = scope.ServiceProvider.GetServices<IRecurringTaskHandler>().ToList();
        var moduleStates = scope.ServiceProvider.GetService<IModuleStateProvider>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        var existing = await db.RecurringTasks.ToDictionaryAsync(x => x.TaskKey, StringComparer.Ordinal, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var added = false;

        foreach (var descriptor in handlers.Select(h => h.Descriptor).Where(d => d.IsBuiltInDefault))
        {
            var key = descriptor.DefaultTaskKey ?? descriptor.TemplateKey;
            if (existing.ContainsKey(key))
            {
                continue;
            }

            var entity = new RecurringTask
            {
                Id = Guid.CreateVersion7(),
                TaskKey = key,
                Name = descriptor.DefaultTaskName ?? descriptor.DisplayName,
                Description = descriptor.Description,
                TemplateKey = descriptor.TemplateKey,
                CronExpression = descriptor.DefaultCron,
                Timezone = "UTC",
                PayloadJson = descriptor.DefaultPayloadJson,
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.RecurringTasks.Add(entity);
            existing[key] = entity;
            added = true;
        }

        if (added)
        {
            await db.SaveChangesAsync(ct);
        }

        var descriptorMap = handlers.Select(h => h.Descriptor)
            .ToDictionary(d => d.TemplateKey, StringComparer.Ordinal);
        foreach (var task in existing.Values)
        {
            if (!task.IsEnabled
                || !descriptorMap.TryGetValue(task.TemplateKey, out var descriptor)
                || (moduleStates is not null && !await moduleStates.IsEnabledAsync(descriptor.OwnerModuleKey, ct)))
            {
                recurringJobs.RemoveIfExists(task.TaskKey);
                continue;
            }

            RecurringTaskService.SyncHangfire(recurringJobs, task);
        }
    }
}
