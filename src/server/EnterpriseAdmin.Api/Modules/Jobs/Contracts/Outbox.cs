namespace EnterpriseAdmin.Api.Modules.Jobs.Contracts;

public interface IOutboxWriter
{
    void Stage<T>(string eventType, T payload, DateTime utcNow);
    void NotifyCommitted();
}

public interface IOutboxHandler
{
    Task HandleAsync(string payloadJson, DateTime createdAtUtc, CancellationToken ct);
}
