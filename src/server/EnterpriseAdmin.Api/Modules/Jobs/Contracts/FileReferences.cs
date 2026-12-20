namespace EnterpriseAdmin.Api.Modules.Jobs.Contracts;

public sealed record FailedSourceRetention(string JobType, string ResourceType, string Purpose);
