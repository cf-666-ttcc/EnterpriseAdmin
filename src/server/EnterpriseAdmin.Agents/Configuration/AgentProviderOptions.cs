using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Agents.Configuration;

public static class AgentProviders
{
    public const string OpenAI = "OpenAI";
    public const string AzureOpenAI = "AzureOpenAI";
    public const string OpenAICompatible = "OpenAICompatible";
    public const string Anthropic = "Anthropic";
    public const string GoogleGemini = "GoogleGemini";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        OpenAI,
        AzureOpenAI,
        OpenAICompatible,
        Anthropic,
        GoogleGemini
    };
}

/// <summary>
/// Runtime configuration for EnterpriseAdmin AI Agents (section "Agents").
/// Supports OpenAI official, Azure OpenAI (v1 endpoint /openai/v1/), and OpenAI-compatible gateways
/// such as DeepSeek, Qwen (DashScope), Ollama, or vLLM.
/// Secrets (ApiKey) must be supplied via environment variables, user secrets, or deployment secrets
/// and must NEVER be persisted into SystemSettings or audit metadata.
/// </summary>
public sealed class AgentProviderOptions
{
    public const string SectionName = "Agents";

    public bool Enabled { get; set; } = true;

    [Required]
    public string Provider { get; set; } = AgentProviders.OpenAI;

    /// <summary>
    /// Optional custom endpoint URL.
    /// - OpenAI: leave null/empty for default https://api.openai.com/v1
    /// - AzureOpenAI: resource root (e.g. https://my-resource.openai.azure.com) or explicit /openai/v1/ URL
    /// - OpenAICompatible: full base URL (e.g. https://api.deepseek.com/v1, https://dashscope.aliyuncs.com/compatible-mode/v1, http://localhost:11434/v1)
    /// </summary>
    public string? Endpoint { get; set; }

    public string? ApiKey { get; set; }

    public string Model { get; set; } = "gpt-4.1-mini";

    public string? OrganizationId { get; set; }

    [Range(1, 20)]
    public int MaxToolRounds { get; set; } = 8;

    [Range(0.0, 2.0)]
    public double Temperature { get; set; } = 0.2;

    [Range(128, 32768)]
    public int MaxOutputTokens { get; set; } = 4096;

    [Range(10, 600)]
    public int RequestTimeoutSeconds { get; set; } = 120;

    public bool RequireApprovalForWriteTools { get; set; } = true;

    public string? SkillsDirectory { get; set; }

    [Range(1, 200)]
    public int RateLimitPermitLimit { get; set; } = 20;

    [Range(1, 3600)]
    public int RateLimitWindowSeconds { get; set; } = 60;

    [Range(1, 64)]
    public int MaxConcurrency { get; set; } = 8;

    public bool ContextCompactionEnabled { get; set; } = true;

    [Range(2000, 128000)]
    public int CompactionTokenBudget { get; set; } = 12000;

    [Range(4, 50)]
    public int CompactionMaxTurns { get; set; } = 12;

    public bool AutoDiagnoseAlerts { get; set; } = true;

    /// <summary>
    /// Controls whether database-configured MCP servers may target private RFC1918/ULA network addresses.
    /// Loopback addresses (localhost / 127.0.0.1 / ::1) are permitted for local dev gateways;
    /// cloud link-local metadata endpoints (169.254.0.0/16, fe80::/10) are always blocked.
    /// </summary>
    public bool AllowPrivateNetworkMcpEndpoints { get; set; }

    /// <summary>
    /// Controls whether LLM provider endpoints (chat / embeddings / model discovery) may target private RFC1918/ULA addresses.
    /// Loopback addresses remain allowed for local dev gateways; cloud link-local metadata (169.254.0.0/16, fe80::/10) is always blocked.
    /// </summary>
    public bool AllowPrivateNetworkProviderEndpoints { get; set; }

    public bool OutputRedactionEnabled { get; set; } = true;

    [Range(0, 100_000_000)]
    public long DailyUserTokenBudget { get; set; }

    [Range(0, 500_000_000)]
    public long DailyGlobalTokenBudget { get; set; }
}
