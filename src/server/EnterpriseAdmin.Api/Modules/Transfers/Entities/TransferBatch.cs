namespace EnterpriseAdmin.Api.Modules.Transfers.Entities;

internal sealed class TransferBatch
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Guid FileId { get; set; }
    public required string FileName { get; set; }
    public required string Digest { get; set; }
    public required string Version { get; set; }
    public required string ScopeJson { get; set; }
    public required string ErrorsJson { get; set; }
    public int Total { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public Guid? JobId { get; set; }
    public string? WrittenJson { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}
