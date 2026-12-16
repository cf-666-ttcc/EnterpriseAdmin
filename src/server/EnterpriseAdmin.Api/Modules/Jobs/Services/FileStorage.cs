using System.Text;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public interface IFileStorage
{
    long MaxUploadSizeBytes { get; }
    string CreateKey(string extension);
    Task WriteAsync(string storageKey, Stream content, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct);
    Task DeleteAsync(string storageKey, CancellationToken ct);
}

/// <summary>
/// Private local-directory file storage. Never uses user-supplied filenames as physical paths,
/// validates file magic bytes against declared extensions, and enforces strict canonical root containment.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    public const long MaxUploadBytes = 10 * 1024 * 1024; // 10 MB

    private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();
    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegMagic = [0xFF, 0xD8, 0xFF];
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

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
    private readonly TimeProvider _timeProvider;

    public long MaxUploadSizeBytes { get; }

    public LocalFileStorage(
        IOptions<StorageOptions> storageOptions,
        IOptions<LimitsOptions> limitsOptions,
        IHostEnvironment env,
        TimeProvider? timeProvider = null)
    {
        var rawRoot = storageOptions.Value.ResolveRootPath(env.ContentRootPath);
        _rootPath = Path.GetFullPath(rawRoot);
        _rootPathWithSeparator = _rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? _rootPath
            : _rootPath + Path.DirectorySeparatorChar;
        MaxUploadSizeBytes = limitsOptions.Value.MaxUploadFileBytes > 0
            ? limitsOptions.Value.MaxUploadFileBytes
            : MaxUploadBytes;
        _timeProvider = timeProvider ?? TimeProvider.System;

        Directory.CreateDirectory(_rootPath);
    }

    public const int MaxOriginalFileNameLength = 256;

    public static string FormatLimitText(long bytes)
    {
        if (bytes >= 1024 * 1024 && bytes % (1024 * 1024) == 0)
        {
            return $"{bytes / (1024 * 1024)}MB";
        }
        if (bytes >= 1024 * 1024)
        {
            return $"{bytes / (1024d * 1024d):0.##}MB";
        }
        if (bytes >= 1024)
        {
            return $"{bytes / 1024d:0.##}KB";
        }
        return $"{bytes}B";
    }

    public static string ValidateFileNameLength(string fileName)
    {
        var safeName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            throw ApiException.BadRequest("FILE_NAME_REQUIRED", "文件名不能为空");
        }
        if (safeName.Length > MaxOriginalFileNameLength)
        {
            throw ApiException.BadRequest("FILE_NAME_TOO_LONG", $"文件名长度不能超过 {MaxOriginalFileNameLength} 个字符");
        }
        return safeName;
    }

    public static string ValidateUpload(string fileName, long sizeBytes, long maxBytes = MaxUploadBytes)
    {
        ValidateFileNameLength(fileName);

        if (sizeBytes <= 0)
        {
            throw ApiException.BadRequest("FILE_EMPTY", "上传文件不能为空");
        }

        if (sizeBytes > maxBytes)
        {
            throw new ApiException(StatusCodes.Status413PayloadTooLarge, "FILE_TOO_LARGE", $"上传文件超过 {FormatLimitText(maxBytes)} 上限");
        }

        var ext = Path.GetExtension(fileName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensionsWithContentType.TryGetValue(ext, out var safeContentType))
        {
            throw ApiException.BadRequest("FILE_TYPE_NOT_ALLOWED", $"不支持的文件类型：{ext}");
        }

        return safeContentType;
    }

    /// <summary>
    /// Verifies file signature (magic bytes) or UTF-8 text integrity against the declared extension,
    /// then rewinds the stream to position 0.
    /// </summary>
    public static async Task ValidateUploadContentAsync(Stream stream, string extension, CancellationToken ct)
    {
        var normalizedExt = extension.Trim().ToLowerInvariant();
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        var buffer = new byte[8192];
        var bytesRead = await ReadHeaderBytesAsync(stream, buffer, ct);
        if (bytesRead == 0)
        {
            throw ApiException.BadRequest("FILE_EMPTY", "上传文件不能为空");
        }

        var sample = buffer.AsSpan(0, bytesRead);
        var valid = normalizedExt switch
        {
            ".pdf" => sample.Length >= PdfMagic.Length && sample[..PdfMagic.Length].SequenceEqual(PdfMagic),
            ".png" => sample.Length >= PngMagic.Length && sample[..PngMagic.Length].SequenceEqual(PngMagic),
            ".jpg" or ".jpeg" => sample.Length >= JpegMagic.Length && sample[..JpegMagic.Length].SequenceEqual(JpegMagic),
            ".csv" or ".txt" => IsValidUtf8TextSample(sample, isTruncated: bytesRead == buffer.Length),
            _ => false
        };

        if (!valid)
        {
            throw ApiException.BadRequest("FILE_CONTENT_MISMATCH", $"文件内容与声明类型 {normalizedExt} 不匹配");
        }

        if (stream.CanSeek)
        {
            stream.Position = 0;
        }
    }

    private static async Task<int> ReadHeaderBytesAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(totalRead), ct);
            if (read == 0)
            {
                break;
            }
            totalRead += read;
        }
        return totalRead;
    }

    private static bool IsValidUtf8TextSample(ReadOnlySpan<byte> sample, bool isTruncated)
    {
        if (sample.IndexOf((byte)0) >= 0)
        {
            return false;
        }

        // If we truncated at 8192 bytes, trim up to 3 trailing bytes of a split multi-byte UTF-8 sequence.
        var inspect = sample;
        if (isTruncated && inspect.Length > 3)
        {
            var cut = inspect.Length;
            var continuationCount = 0;
            while (cut > 0 && continuationCount < 3 && (inspect[cut - 1] & 0xC0) == 0x80)
            {
                cut--;
                continuationCount++;
            }
            if (cut > 0 && (inspect[cut - 1] & 0xC0) == 0xC0)
            {
                cut--;
            }
            inspect = inspect[..cut];
        }

        try
        {
            _ = StrictUtf8.GetCharCount(inspect);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    public string CreateKey(string extension)
    {
        var safeExt = AllowedExtensions.Contains(extension) ? extension.ToLowerInvariant() : ".bin";
        return $"{_timeProvider.GetUtcNow().UtcDateTime:yyyyMMdd}/{Guid.CreateVersion7():N}{safeExt}";
    }

    public async Task WriteAsync(string storageKey, Stream content, CancellationToken ct)
    {
        var fullPath = ResolveSafePath(storageKey);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        var temporary = fullPath + ".tmp";
        try
        {
            await using (var fs = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await content.CopyToAsync(fs, ct);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, fullPath);
        }
        finally
        {
            File.Delete(temporary);
        }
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
        try
        {
            File.Delete(fullPath + ".tmp");
            File.Delete(fullPath);
        }
        catch (DirectoryNotFoundException)
        {
            // A reserved key can be reclaimed before its directory was ever created.
            return Task.CompletedTask;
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
