using System.Net;
using System.Text.RegularExpressions;

namespace NetSwitch.Core;

public enum DownloadStatus { Queued, Probing, Downloading, Paused, Completed, Failed, Cancelled }

public enum DownloadCategory { All, Programs, Compressed, Video, Audio, Documents, DiskImages, Other }

public enum BlockStatus { Pending, Downloading, Completed }

public sealed class DownloadBlock
{
    public int Index { get; set; }
    public long RangeStart { get; set; }
    public long? RangeEnd { get; set; }
    public BlockStatus Status { get; set; } = BlockStatus.Pending;
    public long BytesDownloaded { get; set; }
    public string? OwnerAdapterId { get; set; }
    public long? Length => RangeEnd.HasValue ? RangeEnd.Value - RangeStart + 1 : null;
    public long RemainingBytes => Length is { } len ? Math.Max(0, len - BytesDownloaded) : long.MaxValue;
}

public static class DownloadPlanner
{
    public const long MinBlockBytes = 1024L * 1024;      // 1 MiB
    public const long MaxBlockBytes = 8L * 1024 * 1024;  // 8 MiB
    public const long MinTailRaceBytes = 256L * 1024;    // 256 KiB

    public static DownloadBlock[] PlanBlocks(
        long totalBytes,
        bool splittable,
        int networkCount,
        int streamsPerNetwork = 4,
        long minBlockBytes = MinBlockBytes)
    {
        if (!splittable || totalBytes <= 0)
        {
            return
            [
                new DownloadBlock
                {
                    Index = 0,
                    RangeStart = 0,
                    RangeEnd = totalBytes > 0 ? totalBytes - 1 : null,
                    Status = BlockStatus.Pending
                }
            ];
        }

        var nets = Math.Max(1, networkCount);
        var streams = Math.Clamp(streamsPerNetwork, 1, 16);
        var targetBlocks = nets * streams * 2;
        var minSize = Math.Clamp(minBlockBytes, 64L * 1024, MaxBlockBytes);
        var rawSize = (long)Math.Ceiling((double)totalBytes / targetBlocks);
        var blockSize = Math.Clamp(rawSize, minSize, MaxBlockBytes);
        var count = (int)Math.Ceiling((double)totalBytes / blockSize);

        var blocks = new DownloadBlock[count];
        for (var i = 0; i < count; i++)
        {
            var start = i * blockSize;
            var end = Math.Min(start + blockSize, totalBytes) - 1;
            blocks[i] = new DownloadBlock
            {
                Index = i,
                RangeStart = start,
                RangeEnd = end,
                Status = BlockStatus.Pending
            };
        }
        return blocks;
    }

    public static (DownloadBlock Block, bool IsTailRace)? NextBlock(
        IReadOnlyList<DownloadBlock> blocks,
        string adapterId,
        IReadOnlyDictionary<int, string> avoidAdapter,
        bool allowTailRace = true)
    {
        DownloadBlock? deferred = null;
        for (var i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b.Status != BlockStatus.Pending) continue;
            if (avoidAdapter.TryGetValue(b.Index, out var avoided) &&
                string.Equals(avoided, adapterId, StringComparison.Ordinal))
            {
                deferred ??= b;
                continue;
            }
            return (b, false);
        }
        if (deferred is not null) return (deferred, false);

        if (!allowTailRace) return null;

        // Speculative tail racing: when queue is dry, help finish the slowest trailing block owned by another adapter.
        DownloadBlock? bestRace = null;
        long maxRemaining = MinTailRaceBytes - 1;
        for (var i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b.Status != BlockStatus.Downloading || !b.RangeEnd.HasValue) continue;
            if (string.Equals(b.OwnerAdapterId, adapterId, StringComparison.Ordinal)) continue;
            if (avoidAdapter.TryGetValue(b.Index, out var avoided) &&
                string.Equals(avoided, adapterId, StringComparison.Ordinal)) continue;
            var rem = b.RemainingBytes;
            if (rem > maxRemaining)
            {
                maxRemaining = rem;
                bestRace = b;
            }
        }
        return bestRace is not null ? (bestRace, true) : null;
    }
}

public sealed record DownloadLinkSuggestion(string Url, string FileName, DownloadCategory Category);

public static class DownloadUrlClassifier
{
    private static readonly HashSet<string> DownloadExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".xz", ".bz2",
        ".exe", ".msi", ".msix", ".appx", ".dmg", ".pkg", ".deb", ".rpm", ".apk",
        ".iso", ".img", ".vhd", ".vhdx", ".bin",
        ".mp4", ".mkv", ".webm", ".mov", ".avi", ".flv", ".wmv", ".m4v",
        ".mp3", ".flac", ".wav", ".aac", ".ogg", ".m4a",
        ".pdf", ".docx", ".xlsx", ".pptx", ".epub"
    };

    public static DownloadLinkSuggestion? Analyze(string? text, string? excludedDomainsCsv = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var trimmed = text.Trim();
        if (trimmed.Length > 2048 || trimmed.IndexOfAny(['\r', '\n', ' ']) >= 0) return null;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https")) return null;
        if (string.IsNullOrWhiteSpace(uri.Host)) return null;

        if (!string.IsNullOrWhiteSpace(excludedDomainsCsv))
        {
            foreach (var raw in excludedDomainsCsv.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (uri.Host.Equals(raw, StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.EndsWith("." + raw, StringComparison.OrdinalIgnoreCase))
                    return null;
            }
        }

        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        var ext = Path.GetExtension(path);
        var query = uri.Query;
        var looksLikeDownload =
            (!string.IsNullOrEmpty(ext) && DownloadExtensions.Contains(ext)) ||
            path.Contains("/releases/download/", StringComparison.OrdinalIgnoreCase) ||
            query.Contains("response-content-disposition=attachment", StringComparison.OrdinalIgnoreCase) ||
            query.Contains("download=1", StringComparison.OrdinalIgnoreCase) ||
            query.Contains("download=true", StringComparison.OrdinalIgnoreCase);

        if (!looksLikeDownload) return null;

        var fileName = DownloadFileNaming.SanitizeFileName(Path.GetFileName(path), trimmed);
        var category = DownloadFileNaming.Categorize(fileName);
        return new DownloadLinkSuggestion(trimmed, fileName, category);
    }
}

public static partial class DownloadFileNaming
{
    public static string? ParseContentDisposition(string? headerValue)
    {
        if (string.IsNullOrWhiteSpace(headerValue)) return null;

        // RFC 5987: filename*=UTF-8''encoded-name
        var starMatch = StarFileNameRegex().Match(headerValue);
        if (starMatch.Success)
        {
            var encoded = starMatch.Groups[1].Value.Trim().Trim('"');
            try { return Uri.UnescapeDataString(encoded); }
            catch { return encoded; }
        }

        // Standard: filename="name.zip" or filename=name.zip
        var plainMatch = PlainFileNameRegex().Match(headerValue);
        if (plainMatch.Success)
        {
            var val = plainMatch.Groups[1].Value.Trim().Trim('"');
            return WebUtility.UrlDecode(val);
        }
        return null;
    }

    public static string SanitizeFileName(string? rawName, string fallbackUrl)
    {
        var candidate = rawName;
        if (string.IsNullOrWhiteSpace(candidate) && Uri.TryCreate(fallbackUrl, UriKind.Absolute, out var uri))
        {
            candidate = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
        }
        if (string.IsNullOrWhiteSpace(candidate))
            candidate = $"download-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.bin";

        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = string.Concat(candidate.Trim().Select(c => invalid.Contains(c) ? '_' : c));
        cleaned = cleaned.Trim('.', ' ');
        if (cleaned.Length == 0) cleaned = "download.bin";
        if (cleaned.Length > 140)
        {
            var ext = Path.GetExtension(cleaned);
            cleaned = cleaned[..(140 - ext.Length)] + ext;
        }
        return cleaned;
    }

    public static DownloadCategory Categorize(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".exe" or ".msi" or ".msix" or ".appx" or ".apk" or ".dmg" or ".pkg" or ".deb" or ".rpm" => DownloadCategory.Programs,
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".tgz" or ".xz" or ".bz2" => DownloadCategory.Compressed,
            ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" or ".flv" or ".wmv" or ".m4v" => DownloadCategory.Video,
            ".mp3" or ".flac" or ".wav" or ".aac" or ".ogg" or ".m4a" => DownloadCategory.Audio,
            ".pdf" or ".docx" or ".xlsx" or ".pptx" or ".epub" => DownloadCategory.Documents,
            ".iso" or ".img" or ".vhd" or ".vhdx" or ".bin" => DownloadCategory.DiskImages,
            _ => DownloadCategory.Other
        };
    }

    public static string UniquePath(string folder, string fileName, Func<string, bool> exists)
    {
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var path = Path.Combine(folder, fileName);
        var counter = 1;
        while (exists(path))
        {
            path = Path.Combine(folder, $"{baseName} ({counter++}){ext}");
        }
        return path;
    }

    [GeneratedRegex(@"filename\*\s*=\s*(?:UTF-8|utf-8)''([^;\r\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex StarFileNameRegex();

    [GeneratedRegex(@"filename\s*=\s*""?([^"";\r\n]+)""?", RegexOptions.IgnoreCase)]
    private static partial Regex PlainFileNameRegex();
}
