using System.Net;
using System.Net.Sockets;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Pipeline;
using IP2Region.Net.XDB;

namespace EnterpriseAdmin.Api.Modules.Logging.Infrastructure.GeoIp;

/// <summary>
/// High-performance, privacy-preserving offline city/ISP IP geolocation resolver backed by IP2Region.Net (XDB).
/// Never performs outbound network requests; private/loopback addresses are classified directly and any missing
/// or unreadable XDB file degrades gracefully to <see cref="DefaultIpLocationResolver"/>.
/// </summary>
public sealed partial class Ip2RegionLocationResolver : IIpLocationResolver, IDisposable
{
    public const string DefaultV4RelativePath = "Modules/Logging/Infrastructure/GeoIp/Data/ip2region_v4.xdb";

    private readonly DefaultIpLocationResolver _fallback = new();
    private readonly Searcher? _v4Searcher;
    private readonly Searcher? _v6Searcher;

    public Ip2RegionLocationResolver(
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<Ip2RegionLocationResolver> logger)
    {
        var configuredV4 = configuration["Logging:Ip2RegionDbPath"];
        var v4Path = ResolveExistingPath(configuredV4, DefaultV4RelativePath, environment.ContentRootPath);
        _v4Searcher = TryCreateSearcher(v4Path, "IPv4", logger);

        var configuredV6 = configuration["Logging:Ip2RegionV6DbPath"];
        if (!string.IsNullOrWhiteSpace(configuredV6))
        {
            var v6Path = ResolveExistingPath(configuredV6, null, environment.ContentRootPath);
            _v6Searcher = TryCreateSearcher(v6Path, "IPv6", logger);
        }
    }

    internal Ip2RegionLocationResolver(string? v4DbPath, string? v6DbPath = null)
    {
        if (!string.IsNullOrWhiteSpace(v4DbPath) && File.Exists(v4DbPath))
        {
            _v4Searcher = new Searcher(CachePolicy.Content, v4DbPath);
        }

        if (!string.IsNullOrWhiteSpace(v6DbPath) && File.Exists(v6DbPath))
        {
            _v6Searcher = new Searcher(CachePolicy.Content, v6DbPath);
        }
    }

    public bool IsV4DatabaseLoaded => _v4Searcher is not null;

    public string Resolve(string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return "未知";
        }

        var trimmed = ipAddress.Trim();
        if (!IPAddress.TryParse(trimmed, out var ip))
        {
            return "未知";
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        // Loopback, LAN, CGNAT, link-local, and IPv6 ULA are resolved directly without hitting XDB.
        if (IsNonPublicAddress(ip))
        {
            return _fallback.Resolve(ip.ToString());
        }

        try
        {
            if (ip.AddressFamily == AddressFamily.InterNetwork && _v4Searcher is not null)
            {
                var raw = _v4Searcher.Search(ip);
                var formatted = FormatIp2RegionResult(raw);
                if (!string.IsNullOrWhiteSpace(formatted))
                {
                    return formatted;
                }
            }
            else if (ip.AddressFamily == AddressFamily.InterNetworkV6 && _v6Searcher is not null)
            {
                var raw = _v6Searcher.Search(ip);
                var formatted = FormatIp2RegionResult(raw);
                if (!string.IsNullOrWhiteSpace(formatted))
                {
                    return formatted;
                }
            }
        }
        catch
        {
            // Never disrupt logging pipeline if an individual lookup fails.
        }

        return _fallback.Resolve(ip.ToString());
    }

    /// <summary>
    /// Formats ip2region pipe-delimited output (e.g. "中国|0|浙江省|杭州市|阿里云" or "中国|浙江省|杭州市|阿里云")
    /// into a compact human-readable label ("中国·浙江省·杭州市·阿里云") while stripping "0" placeholders.
    /// </summary>
    public static string? FormatIp2RegionResult(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var parts = raw.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var cleaned = new List<string>(parts.Length);

        foreach (var part in parts)
        {
            if (string.Equals(part, "0", StringComparison.Ordinal)
                || string.Equals(part, "null", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Skip exact duplicates (e.g. municipality repeated across province/city columns)
            if (cleaned.Count > 0 && string.Equals(cleaned[^1], part, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            cleaned.Add(part);
        }

        if (cleaned.Count == 0)
        {
            return null;
        }

        // Preserve consistent LAN wording if XDB reports "内网IP"
        if (cleaned.Any(x => x.Contains("内网", StringComparison.Ordinal)))
        {
            return "局域网 (内网)";
        }

        return string.Join("·", cleaned);
    }

    private static bool IsNonPublicAddress(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            if (bytes[0] == 0
                || bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                || (bytes[0] == 169 && bytes[1] == 254))
            {
                return true;
            }

            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.Equals(IPAddress.IPv6None))
            {
                return true;
            }

            var bytes = ip.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC;
        }

        return true;
    }

    private static string? ResolveExistingPath(string? configuredPath, string? defaultRelativePath, string contentRootPath)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            if (Path.IsPathRooted(configuredPath))
            {
                candidates.Add(configuredPath);
            }
            else
            {
                candidates.Add(Path.Combine(contentRootPath, configuredPath));
                candidates.Add(Path.Combine(AppContext.BaseDirectory, configuredPath));
            }
        }

        if (!string.IsNullOrWhiteSpace(defaultRelativePath))
        {
            candidates.Add(Path.Combine(AppContext.BaseDirectory, defaultRelativePath));
            candidates.Add(Path.Combine(contentRootPath, defaultRelativePath));
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private static Searcher? TryCreateSearcher(string? path, string family, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            LogXdbNotFound(logger, family);
            return null;
        }

        try
        {
            var searcher = new Searcher(CachePolicy.Content, path);
            LogXdbLoaded(logger, family, path);
            return searcher;
        }
        catch (Exception ex)
        {
            LogXdbLoadFailed(logger, family, path, ex);
            return null;
        }
    }

    public void Dispose()
    {
        _v4Searcher?.Dispose();
        _v6Searcher?.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Loaded offline IP2Region {Family} XDB database from '{Path}'.")]
    private static partial void LogXdbLoaded(ILogger logger, string family, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Offline IP2Region {Family} XDB database was not found; falling back to basic offline IP classifier.")]
    private static partial void LogXdbNotFound(ILogger logger, string family);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to load offline IP2Region {Family} XDB database from '{Path}'; falling back to basic offline IP classifier.")]
    private static partial void LogXdbLoadFailed(ILogger logger, string family, string path, Exception exception);
}
