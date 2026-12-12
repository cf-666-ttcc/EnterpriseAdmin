using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public interface IFileStorage
{
    Task<string> SaveAsync(Stream content, string extension, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct);
    Task DeleteAsync(string storageKey, CancellationToken ct);
}

/// <summary>
/// Private local-directory file storage. Never uses user-supplied filenames as physical paths.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    public const long MaxUploadBytes = 10 * 1024 * 1024; // 10 MB

    public static readonly IReadOnlySet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".csv", ".pdf", ".png", ".jpg", ".jpeg", ".txt"
    };

    private readonly string _rootPath;

    public LocalFileStorage(IConfiguration configuration, IHostEnvironment env)
    {
        var configured = configuration["Storage:LocalPath"];
        _rootPath = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(env.ContentRootPath, "App_Data", "private-files")
            : configured;
        Directory.CreateDirectory(_rootPath);
    }

    public static void ValidateUpload(string fileName, long sizeBytes)
    {
        if (sizeBytes <= 0)
        {
            throw ApiException.BadRequest("FILE_EMPTY", "上传文件不能为空");
        }

        if (sizeBytes > MaxUploadBytes)
        {
            throw new ApiException(StatusCodes.Status413PayloadTooLarge, "FILE_TOO_LARGE", "上传文件超过 10MB 上限");
        }

        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
        {
            throw ApiException.BadRequest("FILE_TYPE_NOT_ALLOWED", $"不支持的文件类型：{ext}");
        }
    }

    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken ct)
    {
        var safeExt = AllowedExtensions.Contains(extension) ? extension.ToLowerInvariant() : ".bin";
        var key = $"{DateTime.UtcNow:yyyyMMdd}/{Guid.NewGuid():N}{safeExt}";
        var fullPath = Path.Combine(_rootPath, key.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await using var fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(fs, ct);
        return key;
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct)
    {
        var fullPath = Path.Combine(_rootPath, storageKey.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fullPath))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
    }

    public Task DeleteAsync(string storageKey, CancellationToken ct)
    {
        var fullPath = Path.Combine(_rootPath, storageKey.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
        return Task.CompletedTask;
    }
}
