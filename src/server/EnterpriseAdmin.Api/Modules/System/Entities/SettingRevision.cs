namespace EnterpriseAdmin.Api.Modules.System.Entities;

public sealed class SettingRevision
{
    public Guid Id { get; set; }
    public string Group { get; set; } = string.Empty;
    public int VersionNumber { get; set; }
    public string ValuesJson { get; set; } = "{}";
    public string DiffJson { get; set; } = "[]";
    public string Reason { get; set; } = string.Empty;
    public Guid? RestoredFromRevisionId { get; set; }
    public Guid ActorId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string? TraceId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
