using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Data;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.EntityFrameworkCore.Storage;

namespace EnterpriseAdmin.UnitTests;

internal sealed class StubIntegrationEventBus : IIntegrationEventBus
{
    public List<object> PublishedEvents { get; } = [];

    public Task SaveAndPublishAsync<TEvent>(
        AppDbContext db,
        TEvent integrationEvent,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent =>
        SaveAndPublishAsync(db, integrationEvent, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase), ct);

    public async Task SaveAndPublishAsync<TEvent>(
        AppDbContext db,
        TEvent integrationEvent,
        IDictionary<string, string?> headers,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent
    {
        await db.SaveChangesAsync(ct);
        PublishedEvents.Add(integrationEvent!);
    }

    public Task<IDbContextTransaction?> BeginTransactionAsync(AppDbContext db, CancellationToken ct = default) =>
        Task.FromResult<IDbContextTransaction?>(null);

    public Task PublishInTransactionAsync<TEvent>(
        TEvent integrationEvent,
        IDictionary<string, string?>? headers = null,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent
    {
        PublishedEvents.Add(integrationEvent!);
        return Task.CompletedTask;
    }
}

internal sealed class StubBackgroundJobClient : IBackgroundJobClient
{
    private int _seq;
    public List<(Job Job, IState State, string Id)> Created { get; } = [];
    public List<string> Deleted { get; } = [];

    public string Create(Job job, IState state)
    {
        var id = (++_seq).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Created.Add((job, state, id));
        return id;
    }

    public bool ChangeState(string jobId, IState state, string expectedState) => true;

    public bool Delete(string jobId, string expectedState)
    {
        Deleted.Add(jobId);
        return true;
    }
}

internal sealed class StubRecurringJobManager : IRecurringJobManager
{
    public Dictionary<string, (Job Job, string Cron, RecurringJobOptions Options)> Registered { get; } = new(StringComparer.Ordinal);
    public List<string> Removed { get; } = [];
    public List<string> Triggered { get; } = [];

    public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options) =>
        Registered[recurringJobId] = (job, cronExpression, options);

    public void RemoveIfExists(string recurringJobId)
    {
        Registered.Remove(recurringJobId);
        Removed.Add(recurringJobId);
    }

    public void Trigger(string recurringJobId) => Triggered.Add(recurringJobId);
}
