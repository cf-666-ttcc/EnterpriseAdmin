namespace EnterpriseAdmin.Api.Common.Persistence;

/// <summary>
/// Soft-delete contract for business entities protected by the EF Core "SoftDelete" global query filter.
/// </summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; set; }
    DateTime? DeletedAtUtc { get; set; }
    Guid? DeletedByUserId { get; set; }
}

public static class QueryFilterNames
{
    public const string SoftDelete = "SoftDelete";
}
