namespace EnterpriseAdmin.Api.Modules.Auth.Services;

public sealed record ParsedUserAgent(string Browser, string OperatingSystem, string DeviceSummary);

public static class UserAgentParser
{
    public static ParsedUserAgent Parse(string? userAgent)
    {
        var parsed = EnterpriseAdmin.Api.Common.Security.UserAgentParser.Parse(userAgent);
        return new ParsedUserAgent(parsed.Browser, parsed.OperatingSystem, parsed.DeviceSummary);
    }
}
