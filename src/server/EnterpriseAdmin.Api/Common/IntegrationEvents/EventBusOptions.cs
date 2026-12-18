using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Common.IntegrationEvents;

public sealed class EventBusOptions : IValidatableObject
{
    public const string SectionName = "EventBus";

    [Required]
    public string Transport { get; set; } = "InMemory";

    [Required]
    public string Storage { get; set; } = "PostgreSql";

    [Required]
    public string Schema { get; set; } = "cap";

    public string? DefaultGroupName { get; set; }

    [Range(0, 100)]
    public int FailedRetryCount { get; set; } = 5;

    [Range(1, 3600)]
    public int FailedRetryIntervalSeconds { get; set; } = 60;

    [Range(60, 365 * 24 * 3600)]
    public int SucceedMessageExpiredAfterSeconds { get; set; } = 7 * 24 * 3600;

    [Range(60, 365 * 24 * 3600)]
    public int FailedMessageExpiredAfterSeconds { get; set; } = 30 * 24 * 3600;

    public RabbitMqTransportOptions RabbitMq { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.Equals(Transport, "InMemory", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Transport, "RabbitMQ", StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                $"EventBus:Transport must be 'InMemory' or 'RabbitMQ', got '{Transport}'.",
                [nameof(Transport)]);
        }

        if (!string.Equals(Storage, "PostgreSql", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Storage, "InMemory", StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                $"EventBus:Storage must be 'PostgreSql' or 'InMemory', got '{Storage}'.",
                [nameof(Storage)]);
        }

        if (string.Equals(Transport, "RabbitMQ", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(RabbitMq.HostName))
        {
            yield return new ValidationResult(
                "EventBus:RabbitMq:HostName is required when EventBus:Transport is 'RabbitMQ'.",
                [nameof(RabbitMq)]);
        }
    }
}

public sealed class RabbitMqTransportOptions
{
    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";
    public string ExchangeName { get; set; } = "enterprise_admin.events";
}
