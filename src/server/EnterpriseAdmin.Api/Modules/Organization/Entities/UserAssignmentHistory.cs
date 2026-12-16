namespace EnterpriseAdmin.Api.Modules.Organization.Entities;

public sealed class UserAssignmentHistory
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? FromDepartmentId { get; set; }
    public string? FromDepartmentName { get; set; }
    public Guid? ToDepartmentId { get; set; }
    public string? ToDepartmentName { get; set; }
    public Guid? FromPositionId { get; set; }
    public string? FromPositionName { get; set; }
    public Guid? ToPositionId { get; set; }
    public string? ToPositionName { get; set; }
    public string? Reason { get; set; }
    public Guid OperatorId { get; set; }
    public string OperatorName { get; set; } = string.Empty;
    public Guid? BatchId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
