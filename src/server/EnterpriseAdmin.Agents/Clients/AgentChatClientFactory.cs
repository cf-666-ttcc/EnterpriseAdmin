using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using Anthropic;
using Anthropic.Core;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Mcp;
using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using OpenAI;

namespace EnterpriseAdmin.Agents.Clients;

public sealed record AgentClientDescriptor(
    string Provider,
    string Model,
    string? Endpoint,
    string? ApiKey,
    string? OrganizationId = null,
    int RequestTimeoutSeconds = 120);

public sealed record AgentClientResolution(
    bool IsReady,
    string Provider,
    string Model,
    string? EndpointHost,
    string? UnconfiguredReason,
    IChatClient? ChatClient);

public sealed record AgentEmbeddingResolution(
    bool IsReady,
    string Provider,
    string Model,
    string? EndpointHost,
    string? UnconfiguredReason,
    IEmbeddingGenerator<string, Embedding<float>>? EmbeddingGenerator);

public interface IAgentChatClientFactory
{
    AgentClientResolution Resolve(string? modelOverride = null);
    AgentClientResolution Resolve(AgentClientDescriptor descriptor);
}

public interface IAgentEmbeddingGeneratorFactory
{
    AgentEmbeddingResolution ResolveEmbedding(string? modelOverride = null, int? dimensions = null);
    AgentEmbeddingResolution ResolveEmbedding(AgentClientDescriptor descriptor, int? dimensions = null);
}

/// <summary>
/// Multi-protocol GA client factory supporting OpenAI official, Azure OpenAI (/openai/v1/),
/// OpenAI-compatible gateways (DeepSeek, Qwen/DashScope, Ollama, vLLM), Anthropic Claude native
/// (/v1/messages + Extended/Adaptive Thinking), and Google Gemini native (IChatClient + IEmbeddingGenerator).
/// Kept under class name OpenAICompatibleAgentChatClientFactory for DI and unit-test compatibility.
/// </summary>
public sealed class OpenAICompatibleAgentChatClientFactory(
    IOptionsMonitor<AgentProviderOptions> optionsMonitor,
    IConfiguration configuration) : IAgentChatClientFactory, IAgentEmbeddingGeneratorFactory
{
    public AgentClientResolution Resolve(string? modelOverride = null)
    {
        var opts = optionsMonitor.CurrentValue;
        var descriptor = BuildEnvironmentDescriptor(opts, modelOverride, isEmbedding: false);
        return ResolveInternal(descriptor, featureEnabled: opts.Enabled, allowPrivateNetwork: opts.AllowPrivateNetworkProviderEndpoints);
    }

    public AgentClientResolution Resolve(AgentClientDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var opts = optionsMonitor.CurrentValue;
        return ResolveInternal(descriptor, featureEnabled: opts.Enabled, allowPrivateNetwork: opts.AllowPrivateNetworkProviderEndpoints);
    }

    public AgentEmbeddingResolution ResolveEmbedding(string? modelOverride = null, int? dimensions = null)
    {
        var opts = optionsMonitor.CurrentValue;
        var descriptor = BuildEnvironmentDescriptor(opts, modelOverride, isEmbedding: true);
        return ResolveEmbeddingInternal(descriptor, dimensions, featureEnabled: opts.Enabled, allowPrivateNetwork: opts.AllowPrivateNetworkProviderEndpoints);
    }

    public AgentEmbeddingResolution ResolveEmbedding(AgentClientDescriptor descriptor, int? dimensions = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var opts = optionsMonitor.CurrentValue;
        return ResolveEmbeddingInternal(descriptor, dimensions, featureEnabled: opts.Enabled, allowPrivateNetwork: opts.AllowPrivateNetworkProviderEndpoints);
    }

    private AgentClientDescriptor BuildEnvironmentDescriptor(
        AgentProviderOptions opts,
        string? modelOverride,
        bool isEmbedding)
    {
        var provider = NormalizeProvider(opts.Provider);
        var defaultModel = isEmbedding
            ? (provider == AgentProviders.GoogleGemini ? "gemini-embedding-001" : "text-embedding-3-small")
            : DefaultChatModelForProvider(provider);

        var model = FirstNonEmpty(
            modelOverride,
            isEmbedding ? null : opts.Model,
            provider == AgentProviders.AzureOpenAI
                ? configuration["AZURE_OPENAI_DEPLOYMENT_NAME"]
                : null,
            provider == AgentProviders.Anthropic
                ? configuration["ANTHROPIC_MODEL"]
                : null,
            provider == AgentProviders.GoogleGemini
                ? configuration["GOOGLE_GENAI_MODEL"]
                : null,
            configuration["OPENAI_MODEL"]) ?? defaultModel;

        var rawEndpoint = FirstNonEmpty(
            opts.Endpoint,
            provider == AgentProviders.AzureOpenAI
                ? configuration["AZURE_OPENAI_ENDPOINT"]
                : null,
            provider == AgentProviders.Anthropic
                ? configuration["ANTHROPIC_BASE_URL"]
                : null,
            provider == AgentProviders.GoogleGemini
                ? configuration["GOOGLE_GENAI_BASE_URL"]
                : null,
            configuration["OPENAI_ENDPOINT"]);

        var apiKey = FirstNonEmpty(
            opts.ApiKey,
            provider == AgentProviders.AzureOpenAI
                ? configuration["AZURE_OPENAI_API_KEY"]
                : null,
            provider == AgentProviders.Anthropic
                ? configuration["ANTHROPIC_API_KEY"]
                : null,
            provider == AgentProviders.GoogleGemini
                ? FirstNonEmpty(configuration["GOOGLE_GENAI_API_KEY"], configuration["GEMINI_API_KEY"])
                : null,
            configuration["OPENAI_API_KEY"]);

        return new AgentClientDescriptor(
            Provider: provider,
            Model: model,
            Endpoint: rawEndpoint,
            ApiKey: apiKey,
            OrganizationId: opts.OrganizationId,
            RequestTimeoutSeconds: opts.RequestTimeoutSeconds);
    }

    private static AgentClientResolution ResolveInternal(
        AgentClientDescriptor descriptor,
        bool featureEnabled,
        bool allowPrivateNetwork)
    {
        var provider = NormalizeProvider(descriptor.Provider);
        var model = string.IsNullOrWhiteSpace(descriptor.Model)
            ? DefaultChatModelForProvider(provider)
            : descriptor.Model.Trim();

        if (!featureEnabled)
        {
            return new AgentClientResolution(
                IsReady: false,
                Provider: provider,
                Model: model,
                EndpointHost: null,
                UnconfiguredReason: "AGENT_FEATURE_DISABLED",
                ChatClient: null);
        }

        if (!TryValidateEndpoint(provider, descriptor.Endpoint, allowPrivateNetwork, out var resolvedEndpoint, out var endpointError))
        {
            return new AgentClientResolution(
                IsReady: false,
                Provider: provider,
                Model: model,
                EndpointHost: null,
                UnconfiguredReason: endpointError,
                ChatClient: null);
        }

        var endpointHost = resolvedEndpoint?.Host ?? DefaultEndpointHost(provider);
        var apiKey = string.IsNullOrWhiteSpace(descriptor.ApiKey) ? null : descriptor.ApiKey.Trim();

        // Local loopback gateways (e.g. Ollama / local vLLM / local proxy) may omit an API key; remote endpoints require one.
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            if (IsLoopbackKeyOptional(provider, resolvedEndpoint))
            {
                apiKey = "not-needed";
            }
            else
            {
                return new AgentClientResolution(
                    false,
                    provider,
                    model,
                    endpointHost,
                    "AGENT_API_KEY_MISSING",
                    null);
            }
        }

        var timeoutSeconds = Math.Clamp(descriptor.RequestTimeoutSeconds, 10, 600);
        IChatClient rawChatClient = provider switch
        {
            AgentProviders.Anthropic => CreateAnthropicChatClient(apiKey, model, resolvedEndpoint, timeoutSeconds, allowPrivateNetwork),
            AgentProviders.GoogleGemini => CreateGoogleGeminiClient(apiKey, resolvedEndpoint, timeoutSeconds).AsIChatClient(model),
            _ => CreateOpenAIClient(apiKey, resolvedEndpoint, descriptor.OrganizationId, timeoutSeconds, allowPrivateNetwork)
                .GetChatClient(model)
                .AsIChatClient()
        };

        var chatClient = rawChatClient
            .AsBuilder()
            .Use(inner => new StableStreamingMessageIdChatClient(inner))
            .Build();

        return new AgentClientResolution(
            IsReady: true,
            Provider: provider,
            Model: model,
            EndpointHost: endpointHost,
            UnconfiguredReason: null,
            ChatClient: chatClient);
    }

    private static AgentEmbeddingResolution ResolveEmbeddingInternal(
        AgentClientDescriptor descriptor,
        int? dimensions,
        bool featureEnabled,
        bool allowPrivateNetwork)
    {
        var provider = NormalizeProvider(descriptor.Provider);
        var model = string.IsNullOrWhiteSpace(descriptor.Model)
            ? (provider == AgentProviders.GoogleGemini ? "gemini-embedding-001" : "text-embedding-3-small")
            : descriptor.Model.Trim();

        if (!featureEnabled)
        {
            return new AgentEmbeddingResolution(
                IsReady: false,
                Provider: provider,
                Model: model,
                EndpointHost: null,
                UnconfiguredReason: "AGENT_FEATURE_DISABLED",
                EmbeddingGenerator: null);
        }

        if (provider == AgentProviders.Anthropic)
        {
            return new AgentEmbeddingResolution(
                IsReady: false,
                Provider: provider,
                Model: model,
                EndpointHost: DefaultEndpointHost(provider),
                UnconfiguredReason: "AGENT_EMBEDDING_NOT_SUPPORTED",
                EmbeddingGenerator: null);
        }

        if (!TryValidateEndpoint(provider, descriptor.Endpoint, allowPrivateNetwork, out var resolvedEndpoint, out var endpointError))
        {
            return new AgentEmbeddingResolution(
                IsReady: false,
                Provider: provider,
                Model: model,
                EndpointHost: null,
                UnconfiguredReason: endpointError,
                EmbeddingGenerator: null);
        }

        var endpointHost = resolvedEndpoint?.Host ?? DefaultEndpointHost(provider);
        var apiKey = string.IsNullOrWhiteSpace(descriptor.ApiKey) ? null : descriptor.ApiKey.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            if (IsLoopbackKeyOptional(provider, resolvedEndpoint))
            {
                apiKey = "not-needed";
            }
            else
            {
                return new AgentEmbeddingResolution(
                    IsReady: false,
                    Provider: provider,
                    Model: model,
                    EndpointHost: endpointHost,
                    UnconfiguredReason: "AGENT_API_KEY_MISSING",
                    EmbeddingGenerator: null);
            }
        }

        var timeoutSeconds = Math.Clamp(descriptor.RequestTimeoutSeconds, 10, 600);
        IEmbeddingGenerator<string, Embedding<float>> generator = provider switch
        {
            AgentProviders.GoogleGemini => CreateGoogleGeminiClient(apiKey, resolvedEndpoint, timeoutSeconds)
                .AsIEmbeddingGenerator(model, dimensions),
            _ => CreateOpenAIClient(apiKey, resolvedEndpoint, descriptor.OrganizationId, timeoutSeconds, allowPrivateNetwork)
                .GetEmbeddingClient(model)
                .AsIEmbeddingGenerator(dimensions)
        };

        return new AgentEmbeddingResolution(
            IsReady: true,
            Provider: provider,
            Model: model,
            EndpointHost: endpointHost,
            UnconfiguredReason: null,
            EmbeddingGenerator: generator);
    }

    private static readonly HttpClient SharedPublicSsrfHttpClient = new(
        McpEndpointSecurityValidator.CreateSsrfSafeHttpHandler(allowPrivateNetwork: false),
        disposeHandler: false)
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static readonly HttpClient SharedPrivateAllowedSsrfHttpClient = new(
        McpEndpointSecurityValidator.CreateSsrfSafeHttpHandler(allowPrivateNetwork: true),
        disposeHandler: false)
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static HttpClient GetSsrfSafeHttpClient(bool allowPrivateNetwork) =>
        allowPrivateNetwork ? SharedPrivateAllowedSsrfHttpClient : SharedPublicSsrfHttpClient;

    private static OpenAIClient CreateOpenAIClient(
        string apiKey,
        Uri? resolvedEndpoint,
        string? organizationId,
        int timeoutSeconds,
        bool allowPrivateNetwork)
    {
        var clientOptions = new OpenAIClientOptions
        {
            NetworkTimeout = TimeSpan.FromSeconds(timeoutSeconds),
            Transport = new HttpClientPipelineTransport(GetSsrfSafeHttpClient(allowPrivateNetwork))
        };

        if (resolvedEndpoint is not null)
        {
            clientOptions.Endpoint = resolvedEndpoint;
        }

        if (!string.IsNullOrWhiteSpace(organizationId))
        {
            clientOptions.OrganizationId = organizationId.Trim();
        }

        return new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions);
    }

    private static IChatClient CreateAnthropicChatClient(
        string apiKey,
        string model,
        Uri? resolvedEndpoint,
        int timeoutSeconds,
        bool allowPrivateNetwork)
    {
        var clientOptions = new Anthropic.Core.ClientOptions
        {
            ApiKey = apiKey,
            Timeout = TimeSpan.FromSeconds(timeoutSeconds),
            HttpClient = GetSsrfSafeHttpClient(allowPrivateNetwork)
        };

        if (resolvedEndpoint is not null)
        {
            clientOptions.BaseUrl = NormalizeAnthropicBaseUrl(resolvedEndpoint);
        }

        var anthropicClient = new AnthropicClient(clientOptions);
        var thinkingMode = SupportsAnthropicAdaptiveThinking(model)
            ? AnthropicThinkingMode.Adaptive
            : AnthropicThinkingMode.Extended;

        return anthropicClient
            .AsIChatClient(model, defaultMaxOutputTokens: 4096, thinkingMode: thinkingMode)
            .AsBuilder()
            .ConfigureOptions(options =>
            {
                // In Extended Thinking mode Claude requires max_tokens > thinking.budget_tokens.
                // Ensure active reasoning calls always allocate sufficient headroom.
                if (thinkingMode == AnthropicThinkingMode.Extended
                    && options.Reasoning?.Effort is { } effort
                    && effort != ReasoningEffort.None
                    && (!options.MaxOutputTokens.HasValue || options.MaxOutputTokens.Value < 8192))
                {
                    options.MaxOutputTokens = 8192;
                }
            })
            .Build();
    }

    private static Google.GenAI.Client CreateGoogleGeminiClient(
        string apiKey,
        Uri? resolvedEndpoint,
        int timeoutSeconds)
    {
        var httpOptions = new HttpOptions
        {
            Timeout = timeoutSeconds * 1000
        };

        if (resolvedEndpoint is not null)
        {
            httpOptions.BaseUrl = NormalizeGeminiBaseUrl(resolvedEndpoint);
        }

        return new Google.GenAI.Client(vertexAI: false, apiKey: apiKey, httpOptions: httpOptions);
    }

    private static bool SupportsAnthropicAdaptiveThinking(string model) =>
        model.Contains("4-6", StringComparison.OrdinalIgnoreCase)
        || model.Contains("4.6", StringComparison.OrdinalIgnoreCase)
        || model.Contains("4-7", StringComparison.OrdinalIgnoreCase)
        || model.Contains("4.7", StringComparison.OrdinalIgnoreCase);

    public static string NormalizeAnthropicBaseUrl(Uri endpoint)
    {
        var raw = endpoint.AbsoluteUri.TrimEnd('/');
        if (raw.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw[..^3];
        }

        return raw;
    }

    public static string NormalizeGeminiBaseUrl(Uri endpoint)
    {
        var raw = endpoint.AbsoluteUri.TrimEnd('/');
        if (raw.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw[..^7];
        }
        else if (raw.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw[..^3];
        }

        return raw;
    }

    public static string DefaultChatModelForProvider(string provider) => provider switch
    {
        AgentProviders.Anthropic => "claude-sonnet-4-5",
        AgentProviders.GoogleGemini => "gemini-2.5-flash",
        _ => "gpt-4.1-mini"
    };

    public static string? DefaultEndpointHost(string provider)
    {
        var normalized = NormalizeProvider(provider);
        return normalized switch
        {
            AgentProviders.OpenAI => "api.openai.com",
            AgentProviders.Anthropic => "api.anthropic.com",
            AgentProviders.GoogleGemini => "generativelanguage.googleapis.com",
            _ => null
        };
    }

    public static bool IsLoopbackKeyOptional(string provider, Uri? resolvedEndpoint) =>
        string.Equals(provider, AgentProviders.OpenAICompatible, StringComparison.OrdinalIgnoreCase)
        && resolvedEndpoint is { IsLoopback: true };

    public static bool TryValidateEndpoint(
        string provider,
        string? rawEndpoint,
        out Uri? resolvedEndpoint,
        out string? errorCode) =>
        TryValidateEndpoint(provider, rawEndpoint, allowPrivateNetwork: false, out resolvedEndpoint, out errorCode);

    public static bool TryValidateEndpoint(
        string provider,
        string? rawEndpoint,
        bool allowPrivateNetwork,
        out Uri? resolvedEndpoint,
        out string? errorCode)
    {
        resolvedEndpoint = null;
        errorCode = null;
        var normalizedProvider = NormalizeProvider(provider);

        if (normalizedProvider == AgentProviders.AzureOpenAI)
        {
            if (string.IsNullOrWhiteSpace(rawEndpoint))
            {
                errorCode = "AGENT_ENDPOINT_REQUIRED";
                return false;
            }

            if (!TryNormalizeAzureOpenAIV1Endpoint(rawEndpoint, out resolvedEndpoint))
            {
                errorCode = "AGENT_ENDPOINT_INVALID";
                return false;
            }

            if (!ValidateEndpointUriSecurity(resolvedEndpoint!, allowPrivateNetwork, out errorCode))
            {
                resolvedEndpoint = null;
                return false;
            }

            return true;
        }

        if (!string.IsNullOrWhiteSpace(rawEndpoint))
        {
            if (!Uri.TryCreate(rawEndpoint.Trim(), UriKind.Absolute, out resolvedEndpoint)
                || (resolvedEndpoint.Scheme != Uri.UriSchemeHttps && resolvedEndpoint.Scheme != Uri.UriSchemeHttp)
                || !string.IsNullOrEmpty(resolvedEndpoint.UserInfo))
            {
                resolvedEndpoint = null;
                errorCode = "AGENT_ENDPOINT_INVALID";
                return false;
            }

            if (!ValidateEndpointUriSecurity(resolvedEndpoint, allowPrivateNetwork, out errorCode))
            {
                resolvedEndpoint = null;
                return false;
            }

            return true;
        }

        if (normalizedProvider == AgentProviders.OpenAICompatible)
        {
            errorCode = "AGENT_ENDPOINT_REQUIRED";
            return false;
        }

        return true;
    }

    private static bool ValidateEndpointUriSecurity(Uri uri, bool allowPrivateNetwork, out string? errorCode)
    {
        errorCode = null;

        if (IPAddress.TryParse(uri.Host, out var literalIp))
        {
            if (!McpEndpointSecurityValidator.IsAddressAllowed(literalIp, allowPrivateNetwork))
            {
                errorCode = "AGENT_ENDPOINT_BLOCKED";
                return false;
            }
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback && !allowPrivateNetwork)
        {
            errorCode = "AGENT_ENDPOINT_HTTPS_REQUIRED";
            return false;
        }

        return true;
    }

    public static string NormalizeProvider(string? rawProvider)
    {
        if (string.IsNullOrWhiteSpace(rawProvider))
        {
            return AgentProviders.OpenAI;
        }

        var trimmed = rawProvider.Trim();
        if (string.Equals(trimmed, AgentProviders.AzureOpenAI, StringComparison.OrdinalIgnoreCase))
        {
            return AgentProviders.AzureOpenAI;
        }

        if (string.Equals(trimmed, AgentProviders.OpenAICompatible, StringComparison.OrdinalIgnoreCase))
        {
            return AgentProviders.OpenAICompatible;
        }

        if (string.Equals(trimmed, AgentProviders.Anthropic, StringComparison.OrdinalIgnoreCase))
        {
            return AgentProviders.Anthropic;
        }

        if (string.Equals(trimmed, AgentProviders.GoogleGemini, StringComparison.OrdinalIgnoreCase))
        {
            return AgentProviders.GoogleGemini;
        }

        return AgentProviders.OpenAI;
    }

    /// <summary>
    /// Normalizes an Azure OpenAI endpoint to the v1 OpenAI-compatible route (`/openai/v1/`).
    /// Accepts either resource root (`https://my-res.openai.azure.com`) or an explicit `/openai/v1/` path.
    /// </summary>
    public static bool TryNormalizeAzureOpenAIV1Endpoint(string rawEndpoint, out Uri? normalized)
    {
        normalized = null;
        if (!Uri.TryCreate(rawEndpoint.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback)
        {
            return false;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (string.IsNullOrEmpty(path))
        {
            var builder = new UriBuilder(uri) { Path = "/openai/v1/" };
            normalized = builder.Uri;
            return true;
        }

        if (path.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase))
        {
            var builder = new UriBuilder(uri) { Path = $"{path}/" };
            normalized = builder.Uri;
            return true;
        }

        if (path.EndsWith("/openai", StringComparison.OrdinalIgnoreCase))
        {
            var builder = new UriBuilder(uri) { Path = $"{path}/v1/" };
            normalized = builder.Uri;
            return true;
        }

        normalized = uri;
        return true;
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return null;
    }
}
