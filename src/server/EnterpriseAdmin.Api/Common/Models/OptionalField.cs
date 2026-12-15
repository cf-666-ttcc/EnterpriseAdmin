using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EnterpriseAdmin.Api.Common.Models;

/// <summary>
/// Distinguishes an omitted JSON property (IsSpecified = false) from an explicitly supplied
/// value including null (IsSpecified = true) for safe HTTP PATCH semantics.
/// </summary>
[JsonConverter(typeof(OptionalJsonConverterFactory))]
[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Intentional HTTP PATCH wrapper type name in C#-only API.")]
public readonly struct Optional<T>
{
    public bool IsSpecified { get; }
    public T? Value { get; }

    public Optional(T? value)
    {
        IsSpecified = true;
        Value = value;
    }

    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Factory property Optional<T>.Unspecified improves PATCH call-site clarity.")]
    public static Optional<T> Unspecified => default;

    public static implicit operator Optional<T>(T? value) => new(value);
}

public sealed class OptionalJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Optional<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var innerType = typeToConvert.GetGenericArguments()[0];
        var converterType = typeof(OptionalJsonConverter<>).MakeGenericType(innerType);
        return (JsonConverter)Activator.CreateInstance(converterType)!;
    }

    private sealed class OptionalJsonConverter<T> : JsonConverter<Optional<T>>
    {
        public override bool HandleNull => true;

        public override Optional<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return new Optional<T>(default);
            }

            var value = JsonSerializer.Deserialize<T>(ref reader, options);
            return new Optional<T>(value);
        }

        public override void Write(Utf8JsonWriter writer, Optional<T> value, JsonSerializerOptions options)
        {
            if (!value.IsSpecified)
            {
                writer.WriteNullValue();
                return;
            }

            JsonSerializer.Serialize(writer, value.Value, options);
        }
    }
}
