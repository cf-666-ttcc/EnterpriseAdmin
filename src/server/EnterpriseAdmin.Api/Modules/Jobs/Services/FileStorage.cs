using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public interface IFileStorage
{
    long MaxUploadSizeBytes { get; }
    Task<string> SaveAsync(Stream content, string extension, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct);
    Task DeleteAsync(string storageKey, CancellationToken ct);
}

/// <summary>
/// Private local-directory file storage. Never uses user-supplied filenames as physical paths
/// and enforces strict canonical root containment to prevent path traversal.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    public const long MaxUploadBytes = 10 * 1024 * 1024; // 10 MB

    public static readonly IReadOnlyDictionary<string, string> AllowedExtensionsWithContentType =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".csv"] = "text/csv; charset=utf-8",
            [".pdf"] = "application/pdf",
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".txt"] = "text/plain; charset=utf-8"
        };

    public static readonly IReadOnlySet<string> AllowedExtensions =
        new HashSet<string>(AllowedExtensionsWithContentType.Keys, StringComparer.OrdinalIgnoreCase);

    private readonly string _rootPath;
    private readonly string _rootPathWithSeparator;

    public long MaxUploadSizeBytes { get; }

    public LocalFileStorage(
        IOptions<StorageOptions> storageOptions,
        IOptions<LimitsOptions> limitsOptions,
        IHostEnvironment env)
    {
        var rawRoot = storageOptions.Value.ResolveRootPath(env.ContentRootPath);
        _rootPath = Path.GetFullPath(rawRoot);
        _rootPathWithSeparator = _rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? _rootPath
            : _rootPath + Path.DirectorySeparatorChar;
        MaxUploadSizeBytes = limitsOptions.Value.MaxUploadFileBytes > 0
            ? limitsOptions.Value.MaxUploadFileBytes
            : MaxUploadBytes;

        Directory.CreateDirectory(_rootPath);
    }

    public static string ValidateUpload(string fileName, long sizeBytes, long maxBytes = MaxUploadBytes)
    {
        if (sizeBytes <= 0)
        {
            throw ApiException.BadRequest("FILE_EMPTY", "上传文件不能为空");
        }

        if (sizeBytes > maxBytes)
        {
            throw new ApiException(StatusCodes.Status413PayloadTooLarge, "FILE_TOO_LARGE", $"上传文件超过 {maxBytes / (1024 * 1024)}MB 上限");
        }

        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensionsWithContentType.TryGetValue(ext, out var safeContentType))
        {
            throw ApiException.BadRequest("FILE_TYPE_NOT_ALLOWED", $"不支持的文件类型：{ext}");
        }

        return safeContentType;
    }

    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken ct)
    {
        var safeExt = AllowedExtensions.Contains(extension) ? extension.ToLowerInvariant() : ".bin";
        var key = $"{DateTime.UtcNow:yyyyMMdd}/{Guid.NewGuid():N}{safeExt}";
        var fullPath = ResolveSafePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await using var fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(fs, ct);
        return key;
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct)
    {
        var fullPath = ResolveSafePath(storageKey);
        if (!File.Exists(fullPath))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
    }

    public Task DeleteAsync(string storageKey, CancellationToken ct)
    {
        var fullPath = ResolveSafePath(storageKey);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
        return Task.CompletedTask;
    }

    public string ResolveSafePath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey) || Path.IsPathRooted(storageKey))
        {
            throw ApiException.BadRequest("INVALID_STORAGE_KEY", "无效的文件存储键");
        }

        var relative = storageKey.Replace('/', Path.DirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(_rootPath, relative));
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!combined.StartsWith(_rootPathWithSeparator, comparison))
        {
            throw ApiException.BadRequest("INVALID_STORAGE_KEY", "非法的文件路径访问");
        }

        return combined;
    }
}
