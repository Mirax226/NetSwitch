using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed record UpdateCheckResult(bool UpdateAvailable, UpdateReleaseInfo? Release, string Message);
internal sealed record StagedUpdate(string Version, string StagedExePath, string SourceSummary);

internal static class AppUpdater
{
    internal static string CurrentVersion
    {
        get
        {
            var v = typeof(AppUpdater).Assembly.GetName().Version;
            return v is not null ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "2.3.0";
        }
    }

    internal static string UpdatesFolder => Path.Combine(Preferences.Folder, "updates");
    internal static string StagingFolder => Path.Combine(UpdatesFolder, "staging");

    internal static void CleanupLeftoverBackup(string? exePath = null)
    {
        try
        {
            var target = string.IsNullOrWhiteSpace(exePath) ? Application.ExecutablePath : exePath;
            var bak = target + ".bak";
            if (File.Exists(bak)) File.Delete(bak);
        }
        catch { }
    }

    internal static async Task<UpdateCheckResult> CheckForUpdateAsync(string? sourceUrl, CancellationToken ct)
    {
        var current = CurrentVersion;
        var candidates = UpdateSourceParser.ResolveCandidateSources(sourceUrl);
        UpdateCheckResult? bestUpToDate = null;
        Exception? lastError = null;

        foreach (var candidate in candidates)
        {
            try
            {
                var res = await CheckSingleSourceAsync(candidate, current, ct).ConfigureAwait(false);
                if (res.UpdateAvailable) return res;
                bestUpToDate ??= res;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
            }
        }

        if (bestUpToDate is not null) return bestUpToDate;
        if (lastError is not null) throw lastError;
        return new UpdateCheckResult(false, null, Strings.F("You are up to date (v{0}).", current));
    }

    private static async Task<UpdateCheckResult> CheckSingleSourceAsync(string effectiveSource, string current, CancellationToken ct)
    {
        var (kind, resolved) = UpdateSourceParser.NormalizeEndpoint(effectiveSource);
        if (kind == "Empty")
            return new UpdateCheckResult(false, null, Strings.T("Enter a GitHub repo (owner/repo), manifest URL, or use 'Install from Local ZIP / EXE…' below."));

        if (kind == "LocalFolder")
        {
            if (!Directory.Exists(resolved))
                return new UpdateCheckResult(false, null, $"Folder not found: {resolved}");

            var files = Directory.EnumerateFiles(resolved, "NetSwitch*.*", SearchOption.TopDirectoryOnly)
                .Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            var newest = UpdateSourceParser.FindNewestLocalPackage(files, current);
            return newest is not null
                ? new UpdateCheckResult(true, newest, Strings.F("New version v{0} is available!", newest.Version))
                : new UpdateCheckResult(false, null, Strings.F("You are up to date (v{0}).", current));
        }

        using var client = CreateClient();
        var json = await client.GetStringAsync(resolved, ct).ConfigureAwait(false);
        var info = kind == "GitHubReleases"
            ? UpdateSourceParser.ParseGitHubReleaseJson(json)
            : UpdateSourceParser.ParseCustomManifestJson(json);

        if (info is null)
            throw new InvalidDataException("Could not parse update metadata from source.");

        if (!string.IsNullOrWhiteSpace(info.SumsUrl) && string.IsNullOrWhiteSpace(info.Sha256))
        {
            try
            {
                var sumsText = await client.GetStringAsync(info.SumsUrl, ct).ConfigureAwait(false);
                var hash = UpdateSourceParser.ExtractHashFromSums(sumsText, info.FileName);
                if (!string.IsNullOrWhiteSpace(hash)) info = info with { Sha256 = hash };
            }
            catch { }
        }

        return AppVersion.IsNewer(info.Version, current)
            ? new UpdateCheckResult(true, info, Strings.F("New version v{0} is available!", info.Version))
            : new UpdateCheckResult(false, info, Strings.F("You are up to date (v{0}).", current));
    }

    internal static async Task<StagedUpdate> StageFromReleaseAsync(
        UpdateReleaseInfo release,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        if (release.IsLocalFile)
            return await StageFromLocalFileAsync(release.DownloadUrl, ct).ConfigureAwait(false);

        Directory.CreateDirectory(UpdatesFolder);
        Directory.CreateDirectory(StagingFolder);
        var downloadUrl = UpdateSourceParser.NormalizeDownloadUrl(release.DownloadUrl);
        var isExe = (release.FileName ?? downloadUrl).EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        var tempDownload = Path.Combine(UpdatesFolder, $"download-{Guid.NewGuid():N}" + (isExe ? ".exe" : ".zip"));
        try
        {
            using var handler = new SocketsHttpHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = true };
            using var client = CreateClient(handler);
            var resp = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            try
            {
                resp.EnsureSuccessStatusCode();

                // Handle Google Drive virus-scan HTML confirmation page if returned
                if (resp.Content.Headers.ContentType?.MediaType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
                {
                    var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var confirmUrl = UpdateSourceParser.TryExtractDriveConfirmUrl(html, resp.RequestMessage?.RequestUri);
                    resp.Dispose();
                    if (string.IsNullOrWhiteSpace(confirmUrl))
                        throw new InvalidDataException("Download server returned an HTML page instead of the update archive.");
                    resp = await client.GetAsync(confirmUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                    resp.EnsureSuccessStatusCode();
                }

                var total = resp.Content.Headers.ContentLength ?? release.SizeBytes ?? 0;

                await using (var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var fs = File.Create(tempDownload))
                {
                    var buf = new byte[65536];
                    long downloaded = 0;
                    int read;
                    while ((read = await netStream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                    {
                        await fs.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                        downloaded += read;
                        if (total > 0) progress?.Report(Math.Clamp(100.0 * downloaded / total, 0, 100));
                    }
                }
            }
            finally
            {
                resp.Dispose();
            }

            if (!string.IsNullOrWhiteSpace(release.Sha256))
            {
                await using var verifyStream = File.OpenRead(tempDownload);
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(verifyStream, ct).ConfigureAwait(false));
                if (!UpdateSourceParser.VerifySha256(actual, release.Sha256))
                    throw new InvalidDataException($"SHA-256 verification failed for update package (expected {release.Sha256[..12]}…).");
            }

            var staged = await StageFromLocalFileAsync(tempDownload, ct).ConfigureAwait(false);
            return staged with { Version = string.IsNullOrWhiteSpace(release.Version) ? staged.Version : release.Version };
        }
        finally
        {
            try { if (File.Exists(tempDownload)) File.Delete(tempDownload); } catch { }
        }
    }

    internal static Task<StagedUpdate> StageFromLocalFileAsync(string localPath, CancellationToken ct) =>
        StageFromLocalFileAsync(localPath, StagingFolder, minExeBytes: 64, ct);

    internal static async Task<StagedUpdate> StageFromLocalFileAsync(string localPath, string stagingDir, long minExeBytes, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(localPath) || !File.Exists(localPath))
            throw new FileNotFoundException("Selected update package was not found.", localPath);

        var fullLocal = Path.GetFullPath(localPath);
        var fullStaging = Path.GetFullPath(stagingDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var insideStaging = fullLocal.StartsWith(fullStaging, StringComparison.OrdinalIgnoreCase);

        if (Directory.Exists(stagingDir))
        {
            if (insideStaging)
            {
                var siblingTemp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(stagingDir)) ?? Path.GetTempPath(),
                    $"staging-src-{Guid.NewGuid():N}{Path.GetExtension(localPath)}");
                File.Copy(localPath, siblingTemp, overwrite: true);
                localPath = siblingTemp;
            }
            try { Directory.Delete(stagingDir, recursive: true); } catch { }
        }
        Directory.CreateDirectory(stagingDir);

        var stagedExe = Path.Combine(stagingDir, "NetSwitch.exe");
        if (localPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            await Task.Run(() =>
            {
                using var archive = ZipFile.OpenRead(localPath);
                var entry = archive.Entries.FirstOrDefault(e =>
                    e.Name.Equals("NetSwitch.exe", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("ZIP archive does not contain NetSwitch.exe.");
                ct.ThrowIfCancellationRequested();
                entry.ExtractToFile(stagedExe, overwrite: true);
            }, ct).ConfigureAwait(false);
        }
        else if (localPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            await Task.Run(() => File.Copy(localPath, stagedExe, overwrite: true), ct).ConfigureAwait(false);
        }
        else
        {
            throw new InvalidDataException("Select a .zip release archive or NetSwitch.exe file.");
        }

        ValidatePeExecutable(stagedExe, minExeBytes);

        var detectedVer = DetectVersion(stagedExe, localPath);
        return new StagedUpdate(detectedVer, stagedExe, Path.GetFileName(localPath));
    }

    internal static string BuildApplyScript(int currentPid, string stagedExePath, string targetExePath, string relaunchArgs)
    {
        static string Esc(string s) => s.Replace("'", "''");
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$pidToWait = {currentPid}");
        sb.AppendLine($"$staged = '{Esc(stagedExePath)}'");
        sb.AppendLine($"$target = '{Esc(targetExePath)}'");
        sb.AppendLine("$backup = $target + '.bak'");
        sb.AppendLine($"$launchArgs = '{Esc(relaunchArgs)}'");
        sb.AppendLine("for ($i = 0; $i -lt 60; $i++) {");
        sb.AppendLine("    if (-not (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue)) { break }");
        sb.AppendLine("    Start-Sleep -Milliseconds 250");
        sb.AppendLine("}");
        sb.AppendLine("$copied = $false");
        sb.AppendLine("for ($attempt = 0; $attempt -lt 6; $attempt++) {");
        sb.AppendLine("    try {");
        sb.AppendLine("        if (Test-Path -LiteralPath $target) { Copy-Item -LiteralPath $target -Destination $backup -Force }");
        sb.AppendLine("        Copy-Item -LiteralPath $staged -Destination $target -Force");
        sb.AppendLine("        $copied = $true");
        sb.AppendLine("        break");
        sb.AppendLine("    } catch {");
        sb.AppendLine("        Start-Sleep -Milliseconds 350");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine("if (-not $copied -and (Test-Path -LiteralPath $backup)) {");
        sb.AppendLine("    try { Copy-Item -LiteralPath $backup -Destination $target -Force } catch {}");
        sb.AppendLine("}");
        sb.AppendLine("if ($copied) {");
        sb.AppendLine("    Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("    Remove-Item -LiteralPath $staged -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("}");
        sb.AppendLine("Start-Process -FilePath $target -ArgumentList $launchArgs");
        sb.AppendLine("Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue");
        return sb.ToString();
    }

    internal static void LaunchSelfUpdateAndExit(
        string stagedExePath,
        bool preserveArmed,
        bool startInTray,
        Action triggerAppExit)
    {
        var targetExe = Application.ExecutablePath;
        var args = new List<string> { "--handoff" };
        if (startInTray) args.Add("--tray");
        if (preserveArmed && Program.Elevated) args.Add("--arm");

        var scriptPath = Path.Combine(Path.GetTempPath(), $"netswitch-update-{Guid.NewGuid():N}.ps1");
        var script = BuildApplyScript(Environment.ProcessId, stagedExePath, targetExe, string.Join(' ', args));
        File.WriteAllText(scriptPath, script, Encoding.UTF8);

        var needsElevation = !CanWriteToDirectory(Path.GetDirectoryName(targetExe) ?? "");
        var psi = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"")
        {
            UseShellExecute = needsElevation,
            CreateNoWindow = !needsElevation,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        if (needsElevation) psi.Verb = "runas";

        Process.Start(psi)?.Dispose();
        triggerAppExit();
    }

    private static void ValidatePeExecutable(string exePath, long minBytes)
    {
        var fi = new FileInfo(exePath);
        if (!fi.Exists || fi.Length < minBytes)
            throw new InvalidDataException("Update executable is missing or too small.");
        using var fs = File.OpenRead(exePath);
        if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z')
            throw new InvalidDataException("Selected file is not a valid Windows executable (MZ header missing).");
    }

    private static string DetectVersion(string stagedExe, string originalPath)
    {
        try
        {
            var fvi = FileVersionInfo.GetVersionInfo(stagedExe);
            if (!string.IsNullOrWhiteSpace(fvi.FileVersion) && AppVersion.TryParse(fvi.FileVersion, out var fv))
                return fv.ToString(3);
            if (!string.IsNullOrWhiteSpace(fvi.ProductVersion) && AppVersion.TryParse(fvi.ProductVersion, out var pv))
                return pv.ToString(3);
        }
        catch { }
        var fromName = UpdateSourceParser.FindNewestLocalPackage([originalPath], "0.0.0");
        return fromName?.Version ?? "New";
    }

    private static bool CanWriteToDirectory(string dir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            var probe = Path.Combine(dir, $".netswitch-write-test-{Guid.NewGuid():N}");
            using (File.Create(probe)) { }
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    private static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        var client = handler is not null
            ? new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromMinutes(4) }
            : new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"NetSwitch/{CurrentVersion}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
