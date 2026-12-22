using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;

namespace EnterpriseAdmin.Agents.Mcp;

public sealed record McpServerConnectionSpec(
    string Name,
    string Slug,
    string TransportType,
    Uri Endpoint,
    string AuthType,
    string? AuthHeaderName,
    string? AuthSecret,
    int TimeoutSeconds,
    bool AllowPrivateNetwork);

public sealed record McpDiscoveredTool(
    string RawName,
    string NamespacedName,
    string Description);

/// <summary>
/// Optional per-run dynamic authentication context for outbound MCP requests,
/// aligned with official Agent Framework Agent_MCP_PerRun_AuthHeaders sample.
/// </summary>
public sealed record PerRunMcpAuthContext(string Label, string BearerToken);

public static class PerRunMcpAuthScope
{
    private static readonly AsyncLocal<PerRunMcpAuthContext?> CurrentContext = new();

    public static PerRunMcpAuthContext? Current
    {
        get => CurrentContext.Value;
        set => CurrentContext.Value = value;
    }

    public static IDisposable Begin(PerRunMcpAuthContext context)
    {
        var previous = CurrentContext.Value;
        CurrentContext.Value = context;
        return new ScopeReset(previous);
    }

    private sealed class ScopeReset(PerRunMcpAuthContext? previous) : IDisposable
    {
        public void Dispose() => CurrentContext.Value = previous;
    }
}

/// <summary>
/// Attaches per-run bearer credentials strictly over HTTPS and only when the request origin matches
/// the configured MCP server authority (preventing plaintext or cross-origin credential leakage).
/// </summary>
public sealed class PerRunAuthHeaderHandler(Uri serverEndpoint) : DelegatingHandler
{
    private readonly string _serverOrigin = serverEndpoint.GetLeftPart(UriPartial.Authority);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var context = PerRunMcpAuthScope.Current;
        var requestUri = request.RequestUri;

        if (context is not null
            && !string.IsNullOrWhiteSpace(context.BearerToken)
            && requestUri is not null
            && requestUri.Scheme == Uri.UriSchemeHttps
            && string.Equals(requestUri.GetLeftPart(UriPartial.Authority), _serverOrigin, StringComparison.OrdinalIgnoreCase))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.BearerToken);
        }

        return base.SendAsync(request, cancellationToken);
    }
}

public sealed class McpServerConnection : IAsyncDisposable
{
    private readonly HttpClient? _httpClient;
    private readonly IAsyncDisposable? _client;
    private readonly bool _isPooled;

    public McpServerConnection(
        HttpClient? httpClient,
        IAsyncDisposable? client,
        IReadOnlyList<AIFunction> tools,
        bool isPooled = false)
    {
        _httpClient = httpClient;
        _client = client;
        Tools = tools;
        _isPooled = isPooled;
    }

    public IReadOnlyList<AIFunction> Tools { get; }

    public ValueTask DisposeAsync() =>
        _isPooled ? ValueTask.CompletedTask : DisposeOwnedAsync();

    internal async ValueTask DisposeOwnedAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync().ConfigureAwait(false);
        }

        _httpClient?.Dispose();
    }
}

public interface IMcpClientConnector
{
    Task<McpServerConnection> ConnectAndListToolsAsync(
        McpServerConnectionSpec spec,
        CancellationToken ct);

    Task<McpServerConnection> GetOrConnectCachedAsync(
        string cacheKey,
        McpServerConnectionSpec spec,
        CancellationToken ct) =>
        ConnectAndListToolsAsync(spec, ct);

    void InvalidateCache(string keyPrefix)
    {
    }
}

/// <summary>
/// Hardened MCP client connector for remote Streamable HTTP / SSE servers.
/// Enforces DNS/SSRF validation, disables cookies &amp; automatic redirects, supports PerRunAuthHeaderHandler,
/// and provides sliding-TTL connection pooling keyed by server ID + RowVersion to eliminate per-turn handshake latency.
/// </summary>
public sealed class DefaultMcpClientConnector(
    ILoggerFactory? loggerFactory = null,
    TimeProvider? clock = null) : IMcpClientConnector, IAsyncDisposable
{
    private static readonly TimeSpan PoolTtl = TimeSpan.FromMinutes(5);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, CachedMcpEntry> _pool = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

    private sealed class CachedMcpEntry(McpServerConnection connection, DateTimeOffset expiresAtUtc)
    {
        public McpServerConnection Connection { get; } = connection;
        public DateTimeOffset ExpiresAtUtc { get; set; } = expiresAtUtc;
    }

    public Task<McpServerConnection> ConnectAndListToolsAsync(
        McpServerConnectionSpec spec,
        CancellationToken ct) =>
        ConnectInternalAsync(spec, isPooled: false, ct);

    public async Task<McpServerConnection> GetOrConnectCachedAsync(
        string cacheKey,
        McpServerConnectionSpec spec,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        ArgumentNullException.ThrowIfNull(spec);

        var now = _clock.GetUtcNow();
        if (_pool.TryGetValue(cacheKey, out var existing) && existing.ExpiresAtUtc > now)
        {
            existing.ExpiresAtUtc = now + PoolTtl;
            return existing.Connection;
        }

        var gate = _locks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            now = _clock.GetUtcNow();
            if (_pool.TryGetValue(cacheKey, out existing))
            {
                if (existing.ExpiresAtUtc > now)
                {
                    existing.ExpiresAtUtc = now + PoolTtl;
                    return existing.Connection;
                }

                if (_pool.TryRemove(cacheKey, out var expired))
                {
                    await expired.Connection.DisposeOwnedAsync().ConfigureAwait(false);
                }
            }

            var fresh = await ConnectInternalAsync(spec, isPooled: true, ct).ConfigureAwait(false);
            _pool[cacheKey] = new CachedMcpEntry(fresh, _clock.GetUtcNow() + PoolTtl);
            return fresh;
        }
        finally
        {
            gate.Release();
        }
    }

    public void InvalidateCache(string keyPrefix)
    {
        if (string.IsNullOrWhiteSpace(keyPrefix))
        {
            return;
        }

        foreach (var key in _pool.Keys)
        {
            if (key.StartsWith(keyPrefix, StringComparison.Ordinal) && _pool.TryRemove(key, out var removed))
            {
                _ = DisposeQuietlyAsync(removed.Connection);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var key in _pool.Keys.ToList())
        {
            if (_pool.TryRemove(key, out var entry))
            {
                await entry.Connection.DisposeOwnedAsync().ConfigureAwait(false);
            }
        }

        foreach (var gate in _locks.Values)
        {
            gate.Dispose();
        }
        _locks.Clear();
    }

    private static async Task DisposeQuietlyAsync(McpServerConnection connection)
    {
        try
        {
            await connection.DisposeOwnedAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task<McpServerConnection> ConnectInternalAsync(
        McpServerConnectionSpec spec,
        bool isPooled,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var (allowed, errorCode) = await McpEndpointSecurityValidator
            .ValidateResolvedHostAsync(spec.Endpoint, spec.AllowPrivateNetwork, ct)
            .ConfigureAwait(false);
        if (!allowed)
        {
            throw new InvalidOperationException($"MCP endpoint blocked by security policy ({errorCode}).");
        }

        var timeout = TimeSpan.FromSeconds(Math.Clamp(spec.TimeoutSeconds, 5, 120));
        var innerHandler = McpEndpointSecurityValidator.CreateSsrfSafeHttpHandler(spec.AllowPrivateNetwork);
        innerHandler.SslOptions.CertificateRevocationCheckMode =
            System.Security.Cryptography.X509Certificates.X509RevocationMode.Online;
        var handler = new PerRunAuthHeaderHandler(spec.Endpoint)
        {
            InnerHandler = innerHandler
        };

        var httpClient = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = timeout
        };

        var additionalHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.Equals(spec.AuthType, McpAuthTypes.Bearer, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(spec.AuthSecret))
        {
            httpClient.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", spec.AuthSecret.Trim());
        }
        else if (string.Equals(spec.AuthType, McpAuthTypes.ApiKeyHeader, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(spec.AuthHeaderName)
            && !string.IsNullOrWhiteSpace(spec.AuthSecret))
        {
            additionalHeaders[spec.AuthHeaderName.Trim()] = spec.AuthSecret.Trim();
        }

        var transportMode = string.Equals(spec.TransportType, McpTransportTypes.Sse, StringComparison.OrdinalIgnoreCase)
            ? HttpTransportMode.Sse
            : HttpTransportMode.StreamableHttp;

        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = spec.Endpoint,
                Name = spec.Name,
                TransportMode = transportMode,
                ConnectionTimeout = timeout,
                AdditionalHeaders = additionalHeaders.Count > 0 ? additionalHeaders : null
            },
            httpClient,
            loggerFactory,
            ownsHttpClient: false);

        McpClient? client = null;
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(timeout);

            client = await McpClient.CreateAsync(
                transport,
                loggerFactory: loggerFactory,
                cancellationToken: connectCts.Token).ConfigureAwait(false);

            var tools = await client.ListToolsAsync(cancellationToken: connectCts.Token).ConfigureAwait(false);
            return new McpServerConnection(httpClient, client, tools.Cast<AIFunction>().ToList(), isPooled);
        }
        catch
        {
            if (client is not null)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
            httpClient.Dispose();
            throw;
        }
    }

    public static AIFunction WrapWithNamespace(string slug, AIFunction tool)
    {
        var namespaced = McpEndpointSecurityValidator.BuildNamespacedToolName(slug, tool.Name);
        return tool is McpClientTool mcpTool
            ? mcpTool.WithName(namespaced)
            : new NamespacedAIFunction(tool, namespaced);
    }

    private sealed class NamespacedAIFunction(AIFunction inner, string namespacedName) : DelegatingAIFunction(inner)
    {
        public override string Name => namespacedName;
    }
}
