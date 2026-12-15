namespace EnterpriseAdmin.Api.Common.Security;

/// <summary>
/// Explicitly documents why a method queries a data-scope-controlled DbSet without
/// ApplyDataScope / CanAccess (e.g. uniqueness checks, auth infrastructure, background handlers).
/// Enforced by ArchitectureTests to prevent accidental unscoped business queries.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = false)]
public sealed class AllowUnscopedQueryAttribute(string reason) : Attribute
{
    public string Reason { get; } = string.IsNullOrWhiteSpace(reason)
        ? throw new ArgumentException("Reason must be provided for unscoped query access.", nameof(reason))
        : reason;
}
