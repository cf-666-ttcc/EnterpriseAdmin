namespace EnterpriseAdmin.Api.Modules.Jobs.Entities;

public sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public required string EventType { get; set; }
    public required string PayloadJson { get; set; }
    public string? TraceParent { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime AvailableAtUtc { get; set; }
    public int Attempts { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
    public Guid LeaseToken { get; set; }
}
