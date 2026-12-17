using System.Text.Json;
using System.Text.RegularExpressions;

namespace NetSwitch.Core;

public sealed record UpdateReleaseInfo(
    string Version,
    string DownloadUrl,
    string? Sha256,
    string? Notes,
    string? FileName,
    long? SizeBytes,
    bool IsLocalFile = false,
    string? SumsUrl = null);

public static class AppVersion
{
    public static bool TryParse(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var clean = raw.Trim().TrimStart('v', 'V');
        var dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean[..dash];
        var plus = clean.IndexOf('+');
        if (plus >= 0) clean = clean[..plus];
        if (!Version.TryParse(clean, out var parsed)) return false;
        version = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build));
        return true;
    }

    public static bool IsNewer(string? candidate, string? current) =>
        TryParse(candidate, out var cand) && TryParse(current, out var curr) && cand > curr;
}

public static partial class UpdateSourceParser
{
    private static readonly Regex RepoShorthandRegex = MyRepoShorthandRegex();
    private static readonly Regex GitHubUrlRegex = MyGitHubUrlRegex();
    private static readonly Regex LocalPackageRegex = MyLocalPackageRegex();
    private static readonly Regex HexSha256Regex = MyHexSha256Regex();

    public static (string Kind, string Resolved) NormalizeEndpoint(string? source)
    {
        var raw = (source ?? "").Trim();
        if (raw.Length == 0) return ("Empty", "");

        if (raw.StartsWith(@"\\", StringComparison.Ordinal) ||
            (raw.Length >= 3 && char.IsLetter(raw[0]) && raw[1] == ':' && (raw[2] == '\\' || raw[2] == '/')) ||
            Directory.Exists(raw))
        {
            return ("LocalFolder", raw);
        }

        var shortMatch = RepoShorthandRegex.Match(raw);
        if (shortMatch.Success)
        {
            var owner = shortMatch.Groups[1].Value;
            var repo = shortMatch.Groups[2].Value;
            return ("GitHubReleases", $"https://api.github.com/repos/{owner}/{repo}/releases/latest");
        }

        var ghMatch = GitHubUrlRegex.Match(raw);
        if (ghMatch.Success)
        {
            var owner = ghMatch.Groups[1].Value;
            var repo = ghMatch.Groups[2].Value;
            return ("GitHubReleases", $"https://api.github.com/repos/{owner}/{repo}/releases/latest");
        }

        if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
        {
            if (uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) &&
                uri.AbsolutePath.Contains("/releases", StringComparison.OrdinalIgnoreCase))
                return ("GitHubReleases", raw);
            return ("CustomManifest", raw);
        }

        return ("Empty", "");
    }

    public static UpdateReleaseInfo? ParseGitHubReleaseJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
        if (string.IsNullOrWhiteSpace(tag) || !AppVersion.TryParse(tag, out var parsedVer)) return null;
        var notes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() : null;

        string? bestUrl = null;
        string? bestName = null;
        long? bestSize = null;
        string? sumsUrl = null;
        var bestScore = -1;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                var dl = asset.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() : null;
                long? sz = asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sv) ? sv : null;
                if (string.IsNullOrWhiteSpace(dl)) continue;

                if (name.Contains("SHA256", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                {
                    sumsUrl = dl;
                    continue;
                }

                var score = name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase) ? 100
                    : name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? 80
                    : name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? 60
                    : -1;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestUrl = dl;
                    bestName = name;
                    bestSize = sz;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(bestUrl)) return null;
        return new UpdateReleaseInfo(parsedVer.ToString(3), bestUrl, null, notes, bestName, bestSize, IsLocalFile: false, SumsUrl: sumsUrl);
    }

    public static UpdateReleaseInfo? ParseCustomManifestJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string? GetProp(params string[] names)
        {
            foreach (var prop in root.EnumerateObject())
                foreach (var n in names)
                    if (prop.Name.Equals(n, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                        return prop.Value.GetString();
            return null;
        }

        var verRaw = GetProp("version", "tag_name", "latestVersion");
        var dlUrl = GetProp("downloadUrl", "url", "assetUrl");
        if (string.IsNullOrWhiteSpace(verRaw) || string.IsNullOrWhiteSpace(dlUrl) || !AppVersion.TryParse(verRaw, out var ver))
            return null;

        var sha = GetProp("sha256", "hash");
        var notes = GetProp("notes", "changelog", "releaseNotes", "body");
        var fileName = GetProp("fileName", "name") ?? Path.GetFileName(Uri.TryCreate(dlUrl, UriKind.Absolute, out var u) ? u.AbsolutePath : dlUrl);
        return new UpdateReleaseInfo(ver.ToString(3), dlUrl, sha, notes, fileName, null);
    }

    public static string? ExtractHashFromSums(string? sumsText, string? targetFileName)
    {
        if (string.IsNullOrWhiteSpace(sumsText)) return null;
        string? fallback = null;
        foreach (var rawLine in sumsText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = HexSha256Regex.Match(rawLine);
            if (!m.Success) continue;
            var hash = m.Groups[1].Value.ToUpperInvariant();
            fallback ??= hash;
            if (!string.IsNullOrWhiteSpace(targetFileName) && rawLine.Contains(targetFileName, StringComparison.OrdinalIgnoreCase))
                return hash;
        }
        return fallback;
    }

    public static bool VerifySha256(string actualHex, string? expectedHex)
    {
        if (string.IsNullOrWhiteSpace(expectedHex)) return true;
        return string.Equals(actualHex.Trim(), expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static UpdateReleaseInfo? FindNewestLocalPackage(IEnumerable<string> filePaths, string currentVersion)
    {
        UpdateReleaseInfo? best = null;
        Version? bestVer = null;

        foreach (var path in filePaths)
        {
            var name = Path.GetFileName(path);
            var m = LocalPackageRegex.Match(name);
            if (!m.Success) continue;
            var verStr = m.Groups[1].Value;
            if (!AppVersion.TryParse(verStr, out var ver)) continue;
            if (!AppVersion.IsNewer(ver.ToString(3), currentVersion)) continue;

            if (bestVer is null || ver > bestVer ||
                (ver == bestVer && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                bestVer = ver;
                long? len = null;
                try { if (File.Exists(path)) len = new FileInfo(path).Length; } catch { }
                best = new UpdateReleaseInfo(ver.ToString(3), path, null, null, name, len, IsLocalFile: true);
            }
        }
        return best;
    }

    [GeneratedRegex(@"^([A-Za-z0-9_.-]+)/([A-Za-z0-9_.-]+)$")]
    private static partial Regex MyRepoShorthandRegex();

    [GeneratedRegex(@"^https?://github\.com/([A-Za-z0-9_.-]+)/([A-Za-z0-9_.-]+)(?:/.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex MyGitHubUrlRegex();

    [GeneratedRegex(@"^NetSwitch[-_ ]v?(\d+\.\d+(?:\.\d+)?)(?:[-_ ].*)?\.(?:zip|exe)$", RegexOptions.IgnoreCase)]
    private static partial Regex MyLocalPackageRegex();

    [GeneratedRegex(@"\b([A-Fa-f0-9]{64})\b")]
    private static partial Regex MyHexSha256Regex();
}
