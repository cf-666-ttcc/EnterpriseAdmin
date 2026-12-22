using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Categories;

namespace EnterpriseAdmin.Api.Modules.Logging.Infrastructure;

/// <summary>
/// Default PostgreSQL batched sink: dispatches every ILogEvent dynamically to registered
/// ILogCategoryHandler implementations (zero hardcoded switch statements).
/// </summary>
public sealed class EfBatchLogSink(
    IServiceScopeFactory scopeFactory,
    IEnumerable<ILogCategoryHandler> handlers) : ILogSink
{
    private readonly IReadOnlyList<ILogCategoryHandler> _handlers = handlers.ToArray();

    public async Task WriteBatchAsync(IReadOnlyList<ILogEvent> batch, CancellationToken ct = default)
    {
        if (batch.Count == 0)
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var staged = 0;
        foreach (var item in batch)
        {
            foreach (var handler in _handlers)
            {
                if (handler.CanHandle(item))
                {
                    handler.Stage(db, item);
                    staged++;
                    break;
                }
            }
        }

        if (staged > 0)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task WriteImmediateAsync(ILogEvent logEvent, CancellationToken ct = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var matched = false;
        foreach (var handler in _handlers)
        {
            if (handler.CanHandle(logEvent))
            {
                handler.Stage(db, logEvent);
                matched = true;
                break;
            }
        }

        if (matched)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
