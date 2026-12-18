namespace EnterpriseAdmin.Api.Common.OpenApi;

/// <summary>
/// Declares the canonical string enum values for a string-typed OpenAPI schema property
/// without altering runtime System.Text.Json serialization or C# DTO signatures.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class OpenApiStringEnumAttribute : Attribute
{
    public IReadOnlyList<string> Values { get; }

    public OpenApiStringEnumAttribute(Type enumType)
    {
        ArgumentNullException.ThrowIfNull(enumType);
        if (!enumType.IsEnum)
        {
            throw new ArgumentException($"Type {enumType.Name} must be an enum.", nameof(enumType));
        }

        Values = Enum.GetNames(enumType);
    }

    public OpenApiStringEnumAttribute(params string[] values)
    {
        Values = values;
    }
}
