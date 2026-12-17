using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed record DownloadProbeInfo(string FinalUrl, string FileName, long TotalBytes, bool Splittable, string? ETag);

internal sealed class DownloadItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Url { get; set; } = "";
    public string FinalUrl { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Folder { get; set; } = "";
    public string DestinationPath { get; set; } = "";
    public DownloadCategory Category { get; set; } = DownloadCategory.Other;
    public long TotalBytes { get; set; }
    public long DownloadedBytes { get; set; }
    public bool Splittable { get; set; }
    public DownloadStatus Status { get; set; } = DownloadStatus.Queued;
    public string Error { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }
    public string[] SelectedAdapterIds { get; set; } = [];
    public int StreamsPerAdapter { get; set; } = 4;
    public double SpeedLimitMbPerSec { get; set; }
    public DownloadBlock[] Blocks { get; set; } = [];
    public Dictionary<string, long> BytesByAdapter { get; set; } = new(StringComparer.Ordinal);

    [JsonIgnore] internal double AggregateSpeedBytesPerSec;
    [JsonIgnore] internal double? EtaSeconds;
    [JsonIgnore] internal readonly ConcurrentDictionary<string, double> SpeedByAdapter = new(StringComparer.Ordinal);
    [JsonIgnore] internal CancellationTokenSource? Cts;
    [JsonIgnore] internal Task? WorkerTask;
    [JsonIgnore] internal readonly object Sync = new();

    internal string PartPath => string.IsNullOrWhiteSpace(DestinationPath) ? "" : DestinationPath + ".netswitch.part";
    internal double ProgressPercent => TotalBytes > 0 ? Math.Clamp(100.0 * DownloadedBytes / TotalBytes, 0, 100) : (Status == DownloadStatus.Completed ? 100 : 0);
}

internal sealed class MultiWanDownloadManager : IDisposable
{
    internal const string SystemAdapterId = "__system__";
    private const double SlowModeBytesPerSec = 1.5 * 1024 * 1024;

    private readonly Func<IReadOnlyList<Adapter>> getAdapters;
    private readonly Func<Settings> getSettings;
    private readonly bool persist;
    private readonly List<DownloadItem> items = [];
    private readonly object listLock = new();
    private readonly ConcurrentDictionary<string, bool> disabledAdapters = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> minBlockOverrides = new(StringComparer.Ordinal);
    private volatile bool slowMode;
    private bool disposed;
    private long lastNotifyTicks;

    internal event Action? Changed;

    internal MultiWanDownloadManager(Func<IReadOnlyList<Adapter>> getAdapters, Func<Settings> getSettings, bool persist = true)
    {
        this.getAdapters = getAdapters;
        this.getSettings = getSettings;
        this.persist = persist;
        slowMode = getSettings().DownloadSlowMode;

        if (persist)
        {
            try
            {
                var saved = JsonFile.Read<List<DownloadItem>>(Preferences.DownloadsState);
                if (saved is not null)
                {
                    foreach (var item in saved)
                    {
                        if (item.Status is DownloadStatus.Downloading or DownloadStatus.Probing or DownloadStatus.Queued)
                            item.Status = DownloadStatus.Paused;
                        foreach (var b in item.Blocks ?? [])
                            if (b.Status == BlockStatus.Downloading) b.Status = BlockStatus.Pending;
                        items.Add(item);
                    }
                }
            }
            catch { }
        }
    }

    internal bool SlowMode => slowMode;

    internal void SetSlowMode(bool enabled)
    {
        slowMode = enabled;
        NotifyChanged(force: true);
    }

    internal bool IsAdapterEnabled(string adapterId) => !disabledAdapters.ContainsKey(adapterId);

    internal void SetAdapterEnabled(string adapterId, bool enabled)
    {
        if (enabled) disabledAdapters.TryRemove(adapterId, out _);
        else disabledAdapters[adapterId] = true;
        NotifyChanged(force: true);
    }

    internal DownloadItem[] Snapshot()
    {
        lock (listLock) return items.ToArray();
    }

    internal double TotalAggregateSpeedBytesPerSec()
    {
        lock (listLock) return items.Where(i => i.Status == DownloadStatus.Downloading).Sum(i => i.AggregateSpeedBytesPerSec);
    }

    internal Dictionary<string, double> LiveSpeedByAdapter()
    {
        var totals = new Dictionary<string, double>(StringComparer.Ordinal);
        lock (listLock)
        {
            foreach (var item in items.Where(i => i.Status == DownloadStatus.Downloading))
            {
                foreach (var (id, spd) in item.SpeedByAdapter)
                    totals[id] = totals.GetValueOrDefault(id) + spd;
            }
        }
        return totals;
    }

    internal static async Task<DownloadProbeInfo> ProbeAsync(string url, Adapter? preferredAdapter, CancellationToken ct)
    {
        using var handler = CreateHandler(preferredAdapter);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NetSwitch/2.1 (Multi-WAN Accelerator)");

        string finalUrl = url;
        long totalBytes = 0;
        bool splittable = false;
        string? cdFile = null;
        string? etag = null;

        try
        {
            using var headReq = new HttpRequestMessage(HttpMethod.Head, url);
            using var headResp = await client.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (headResp.IsSuccessStatusCode)
            {
                finalUrl = headResp.RequestMessage?.RequestUri?.ToString() ?? url;
                totalBytes = headResp.Content.Headers.ContentLength ?? 0;
                splittable = headResp.Headers.AcceptRanges.Any(v => v.Equals("bytes", StringComparison.OrdinalIgnoreCase));
                cdFile = ExtractDispositionFile(headResp);
                etag = headResp.Headers.ETag?.Tag;
            }
        }
        catch { }

        // Fallback probe with Range: bytes=0-0 if HEAD was rejected or didn't report length/range
        if (totalBytes <= 0 || !splittable)
        {
            try
            {
                using var rangeReq = new HttpRequestMessage(HttpMethod.Get, finalUrl);
                rangeReq.Headers.Range = new RangeHeaderValue(0, 0);
                using var rangeResp = await client.SendAsync(rangeReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (rangeResp.StatusCode == HttpStatusCode.PartialContent || rangeResp.IsSuccessStatusCode)
                {
                    finalUrl = rangeResp.RequestMessage?.RequestUri?.ToString() ?? finalUrl;
                    if (rangeResp.Content.Headers.ContentRange is { Length: > 0 } cr)
                    {
                        totalBytes = cr.Length.Value;
                        splittable = true;
                    }
                    else if (totalBytes <= 0 && rangeResp.Content.Headers.ContentLength is { } len and > 0)
                    {
                        totalBytes = len;
                    }
                    cdFile ??= ExtractDispositionFile(rangeResp);
                    etag ??= rangeResp.Headers.ETag?.Tag;
                }
            }
            catch { }
        }

        var fileName = DownloadFileNaming.SanitizeFileName(cdFile, finalUrl);
        return new DownloadProbeInfo(finalUrl, fileName, totalBytes, splittable, etag);
    }

    internal DownloadItem Enqueue(
        string url,
        string? folder,
        string? fileName,
        string[]? selectedAdapterIds,
        int? streamsPerAdapter = null,
        double? speedLimitMbPerSec = null,
        bool startImmediately = true,
        long minBlockBytesOverride = 0)
    {
        var cfg = getSettings();
        var targetFolder = !string.IsNullOrWhiteSpace(folder) ? folder
            : !string.IsNullOrWhiteSpace(cfg.DownloadFolder) ? cfg.DownloadFolder
            : Preferences.DefaultDownloadFolder;
        var cleanName = DownloadFileNaming.SanitizeFileName(fileName, url);
        var adapters = selectedAdapterIds is { Length: > 0 }
            ? selectedAdapterIds
            : ResolveDefaultAdapterIds();

        var item = new DownloadItem
        {
            Url = url.Trim(),
            FinalUrl = url.Trim(),
            FileName = cleanName,
            Folder = targetFolder,
            Category = DownloadFileNaming.Categorize(cleanName),
            Status = startImmediately ? DownloadStatus.Queued : DownloadStatus.Paused,
            SelectedAdapterIds = adapters,
            StreamsPerAdapter = Math.Clamp(streamsPerAdapter ?? cfg.DownloadStreamsPerAdapter, 1, 16),
            SpeedLimitMbPerSec = Math.Max(0, speedLimitMbPerSec ?? cfg.DownloadSpeedLimitMbPerSec)
        };

        if (minBlockBytesOverride > 0) minBlockOverrides[item.Id] = minBlockBytesOverride;
        lock (listLock) items.Insert(0, item);
        SaveState();
        NotifyChanged(force: true);

        if (startImmediately)
            PumpQueue();
        return item;
    }

    internal void Pause(string id)
    {
        var item = Find(id);
        if (item is null) return;
        lock (item.Sync)
        {
            if (item.Status is not (DownloadStatus.Downloading or DownloadStatus.Probing or DownloadStatus.Queued)) return;
            item.Status = DownloadStatus.Paused;
            item.AggregateSpeedBytesPerSec = 0;
            item.EtaSeconds = null;
            item.SpeedByAdapter.Clear();
            item.Cts?.Cancel();
        }
        SaveState();
        NotifyChanged(force: true);
        PumpQueue();
    }

    internal void Resume(string id)
    {
        var item = Find(id);
        if (item is null) return;
        lock (item.Sync)
        {
            if (item.Status is DownloadStatus.Downloading or DownloadStatus.Probing or DownloadStatus.Completed) return;
            item.Status = DownloadStatus.Queued;
            item.Error = "";
        }
        NotifyChanged(force: true);
        PumpQueue();
    }

    internal void Cancel(string id)
    {
        var item = Find(id);
        if (item is null) return;
        lock (item.Sync)
        {
            item.Status = DownloadStatus.Cancelled;
            item.AggregateSpeedBytesPerSec = 0;
            item.EtaSeconds = null;
            item.SpeedByAdapter.Clear();
            item.Cts?.Cancel();
        }
        SaveState();
        NotifyChanged(force: true);
        PumpQueue();
    }

    internal void ReplaceUrl(string id, string newUrl)
    {
        var item = Find(id);
        if (item is null || string.IsNullOrWhiteSpace(newUrl)) return;
        Pause(id);
        lock (item.Sync)
        {
            item.Url = newUrl.Trim();
            item.FinalUrl = newUrl.Trim();
            item.Error = "";
        }
        SaveState();
        NotifyChanged(force: true);
    }

    internal void Remove(string id, bool deleteFile)
    {
        var item = Find(id);
        if (item is null) return;
        var worker = item.WorkerTask;
        var partPath = item.PartPath;
        var destPath = item.DestinationPath;
        Cancel(id);
        lock (listLock) items.Remove(item);
        if (deleteFile)
        {
            if (worker is { IsCompleted: false })
            {
                _ = Task.Run(async () =>
                {
                    try { await worker.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); } catch { }
                    DeleteFileWithRetry(partPath);
                    DeleteFileWithRetry(destPath);
                });
            }
            else
            {
                DeleteFileWithRetry(partPath);
                DeleteFileWithRetry(destPath);
            }
        }
        SaveState();
        NotifyChanged(force: true);
    }

    private static void DeleteFileWithRetry(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return;
                File.Delete(path);
                return;
            }
            catch
            {
                if (attempt < 4) Thread.Sleep(80);
            }
        }
    }

    internal void PauseAll()
    {
        foreach (var item in Snapshot())
            if (item.Status is DownloadStatus.Downloading or DownloadStatus.Probing or DownloadStatus.Queued)
                Pause(item.Id);
    }

    internal void ResumeAll()
    {
        foreach (var item in Snapshot())
            if (item.Status is DownloadStatus.Paused or DownloadStatus.Failed)
                Resume(item.Id);
    }

    internal void ClearCompleted()
    {
        lock (listLock) items.RemoveAll(i => i.Status is DownloadStatus.Completed or DownloadStatus.Cancelled);
        SaveState();
        NotifyChanged(force: true);
    }

    internal Task? GetWorkerTask(string id) => Find(id)?.WorkerTask;

    private DownloadItem? Find(string id)
    {
        lock (listLock) return items.FirstOrDefault(i => i.Id == id);
    }

    private string[] ResolveDefaultAdapterIds()
    {
        var eligible = getAdapters().Where(a => a.Physical && a.Eligible && IsAdapterEnabled(a.Id)).Select(a => a.Id).ToArray();
        return eligible.Length > 0 ? eligible : [SystemAdapterId];
    }

    private void PumpQueue()
    {
        if (disposed) return;
        var maxConcurrent = Math.Clamp(getSettings().MaxConcurrentDownloads, 1, 8);
        List<DownloadItem> toStart = [];
        lock (listLock)
        {
            var active = items.Count(i => i.Status is DownloadStatus.Probing or DownloadStatus.Downloading);
            if (active >= maxConcurrent) return;
            foreach (var item in items.AsEnumerable().Reverse())
            {
                if (active >= maxConcurrent) break;
                if (item.Status != DownloadStatus.Queued) continue;
                item.Status = DownloadStatus.Probing;
                toStart.Add(item);
                active++;
            }
        }
        foreach (var item in toStart)
        {
            var minOverride = minBlockOverrides.GetValueOrDefault(item.Id);
            StartItem(item, minOverride);
        }
    }

    private void StartItem(DownloadItem item, long minBlockBytesOverride)
    {
        lock (item.Sync)
        {
            item.Cts?.Cancel();
            item.Cts?.Dispose();
            item.Cts = new CancellationTokenSource();
            item.Status = DownloadStatus.Probing;
            item.Error = "";
            var ct = item.Cts.Token;
            item.WorkerTask = Task.Run(() => RunDownloadAsync(item, minBlockBytesOverride, ct), ct);
        }
        NotifyChanged(force: true);
    }

    private async Task RunDownloadAsync(DownloadItem item, long minBlockBytesOverride, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(item.Folder);
            var available = getAdapters().Where(a => a.Physical && a.Eligible).ToDictionary(a => a.Id, StringComparer.Ordinal);
            var activeTargets = new List<(string Id, Adapter? Adapter)>();
            foreach (var id in item.SelectedAdapterIds)
            {
                if (id == SystemAdapterId) activeTargets.Add((SystemAdapterId, null));
                else if (available.TryGetValue(id, out var adapter) && IsAdapterEnabled(id))
                    activeTargets.Add((id, adapter));
            }
            if (activeTargets.Count == 0) activeTargets.Add((SystemAdapterId, null));

            // Probe only if not yet planned
            if (item.Blocks.Length == 0)
            {
                var probe = await ProbeAsync(item.FinalUrl, activeTargets[0].Adapter, ct).ConfigureAwait(false);
                lock (item.Sync)
                {
                    item.FinalUrl = probe.FinalUrl;
                    if (string.IsNullOrWhiteSpace(item.DestinationPath))
                    {
                        item.FileName = DownloadFileNaming.SanitizeFileName(
                            string.IsNullOrWhiteSpace(item.FileName) ? probe.FileName : item.FileName,
                            probe.FinalUrl);
                        item.Category = DownloadFileNaming.Categorize(item.FileName);
                        item.DestinationPath = DownloadFileNaming.UniquePath(item.Folder, item.FileName,
                            p => File.Exists(p) || File.Exists(p + ".netswitch.part"));
                    }
                    item.TotalBytes = probe.TotalBytes;
                    item.Splittable = probe.Splittable;
                    var minBlock = minBlockBytesOverride > 0 ? minBlockBytesOverride : DownloadPlanner.MinBlockBytes;
                    item.Blocks = DownloadPlanner.PlanBlocks(probe.TotalBytes, probe.Splittable, activeTargets.Count, item.StreamsPerAdapter, minBlock);
                }
            }
            else
            {
                lock (item.Sync)
                {
                    foreach (var b in item.Blocks)
                        if (b.Status == BlockStatus.Downloading) b.Status = BlockStatus.Pending;
                }
            }

            item.Status = DownloadStatus.Downloading;
            NotifyChanged(force: true);

            // Reset non-completed block bytes on resume cleanly
            using SafeFileHandle fileHandle = File.OpenHandle(
                item.PartPath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.ReadWrite,
                FileOptions.Asynchronous);
            if (item.TotalBytes > 0)
                RandomAccess.SetLength(fileHandle, item.TotalBytes);

            var avoidAdapter = new ConcurrentDictionary<int, string>();
            var activeBlockCts = new ConcurrentDictionary<int, CancellationTokenSource>();
            var bytesSinceTick = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);
            var speedTimer = Stopwatch.StartNew();
            var lastSpeedAt = 0.0;
            var speedLock = new object();

            // Shared token-bucket pacing for SpeedLimit / SlowMode
            long windowBytes = 0;
            var windowSw = Stopwatch.StartNew();
            var paceLock = new object();

            async Task PaceIfNeededAsync(int chunkBytes, CancellationToken token)
            {
                var limitBps = slowMode
                    ? SlowModeBytesPerSec
                    : item.SpeedLimitMbPerSec > 0 ? item.SpeedLimitMbPerSec * 1024 * 1024 : 0;
                if (limitBps <= 0) return;
                int delayMs = 0;
                lock (paceLock)
                {
                    windowBytes += chunkBytes;
                    var elapsedSec = Math.Max(0.01, windowSw.Elapsed.TotalSeconds);
                    var expectedSec = windowBytes / limitBps;
                    if (expectedSec > elapsedSec)
                        delayMs = Math.Min(400, (int)((expectedSec - elapsedSec) * 1000));
                    if (elapsedSec > 1.5)
                    {
                        windowBytes = 0;
                        windowSw.Restart();
                    }
                }
                if (delayMs > 0) await Task.Delay(delayMs, token).ConfigureAwait(false);
            }

            void UpdateSpeedTelemetry()
            {
                var nowSec = speedTimer.Elapsed.TotalSeconds;
                double dt;
                lock (speedLock)
                {
                    dt = nowSec - lastSpeedAt;
                    if (dt < 0.35) return;
                    lastSpeedAt = nowSec;
                }
                double agg = 0;
                foreach (var (aid, _) in activeTargets)
                {
                    var delta = bytesSinceTick.TryRemove(aid, out var removed) ? removed : 0L;
                    var spd = delta / dt;
                    item.SpeedByAdapter[aid] = spd;
                    agg += spd;
                }
                item.AggregateSpeedBytesPerSec = agg;
                item.EtaSeconds = agg > 1 && item.TotalBytes > item.DownloadedBytes
                    ? (item.TotalBytes - item.DownloadedBytes) / agg
                    : null;
                NotifyChanged(force: false);
            }

            var workerCountPerNet = item.Splittable ? item.StreamsPerAdapter : 1;
            var targetsToRun = item.Splittable ? activeTargets : [activeTargets[0]];

            var workers = new List<Task>();
            foreach (var (adapterId, adapterObj) in targetsToRun)
            {
                for (var s = 0; s < workerCountPerNet; s++)
                {
                    var aid = adapterId;
                    var aObj = adapterObj;
                    workers.Add(Task.Run(async () =>
                    {
                        using var handler = CreateHandler(aObj);
                        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
                        client.DefaultRequestHeaders.UserAgent.ParseAdd("NetSwitch/2.1 (Multi-WAN Accelerator)");
                        var buf = new byte[65536];

                        while (!ct.IsCancellationRequested)
                        {
                            DownloadBlock? block = null;
                            bool isRace = false;
                            lock (item.Sync)
                            {
                                var pick = DownloadPlanner.NextBlock(item.Blocks, aid, avoidAdapter, allowTailRace: item.Splittable && targetsToRun.Count > 1);
                                if (pick is null) break;
                                block = pick.Value.Block;
                                isRace = pick.Value.IsTailRace;
                                if (!isRace)
                                {
                                    block.Status = BlockStatus.Downloading;
                                    block.OwnerAdapterId = aid;
                                }
                            }

                            var blockCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            if (!isRace) activeBlockCts[block.Index] = blockCts;

                            long startPos;
                            lock (item.Sync)
                            {
                                startPos = isRace ? block.RangeStart : block.RangeStart + block.BytesDownloaded;
                            }

                            try
                            {
                                using var req = new HttpRequestMessage(HttpMethod.Get, item.FinalUrl);
                                if (item.Splittable && block.RangeEnd.HasValue)
                                    req.Headers.Range = new RangeHeaderValue(startPos, block.RangeEnd.Value);

                                using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, blockCts.Token).ConfigureAwait(false);
                                if (!resp.IsSuccessStatusCode && resp.StatusCode != HttpStatusCode.PartialContent)
                                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");

                                await using var stream = await resp.Content.ReadAsStreamAsync(blockCts.Token).ConfigureAwait(false);
                                var writeOffset = startPos;
                                long localGained = 0;

                                while (true)
                                {
                                    var read = await stream.ReadAsync(buf.AsMemory(), blockCts.Token).ConfigureAwait(false);
                                    if (read == 0) break;

                                    await RandomAccess.WriteAsync(fileHandle, buf.AsMemory(0, read), writeOffset, blockCts.Token).ConfigureAwait(false);
                                    writeOffset += read;
                                    localGained += read;

                                    lock (item.Sync)
                                    {
                                        if (block.Status == BlockStatus.Completed) break;
                                        var newPosInBlock = writeOffset - block.RangeStart;
                                        if (newPosInBlock > block.BytesDownloaded)
                                        {
                                            var delta = newPosInBlock - block.BytesDownloaded;
                                            block.BytesDownloaded = newPosInBlock;
                                            item.DownloadedBytes += delta;
                                            item.BytesByAdapter[aid] = item.BytesByAdapter.GetValueOrDefault(aid) + delta;
                                            block.OwnerAdapterId = aid;
                                        }
                                    }

                                    bytesSinceTick.AddOrUpdate(aid, read, (_, c) => c + read);
                                    UpdateSpeedTelemetry();
                                    await PaceIfNeededAsync(read, blockCts.Token).ConfigureAwait(false);
                                }

                                // Mark completed if full block received (or non-splittable stream finished)
                                bool completedNow = false;
                                lock (item.Sync)
                                {
                                    if (block.Status != BlockStatus.Completed &&
                                        (!block.Length.HasValue || block.BytesDownloaded >= block.Length.Value))
                                    {
                                        block.Status = BlockStatus.Completed;
                                        block.OwnerAdapterId = aid;
                                        if (!item.Splittable && item.TotalBytes <= 0)
                                            item.TotalBytes = item.DownloadedBytes;
                                        completedNow = true;
                                    }
                                }
                                if (completedNow && activeBlockCts.TryRemove(block.Index, out var oldCts))
                                {
                                    try { oldCts.Cancel(); } catch { }
                                }
                            }
                            catch (OperationCanceledException) when (ct.IsCancellationRequested || block.Status == BlockStatus.Completed)
                            {
                                // Normal pause or tail-race winner cancelled us.
                            }
                            catch
                            {
                                avoidAdapter[block.Index] = aid;
                                lock (item.Sync)
                                {
                                    if (!isRace && block.Status == BlockStatus.Downloading)
                                        block.Status = BlockStatus.Pending;
                                }
                                try { await Task.Delay(600, ct).ConfigureAwait(false); } catch { break; }
                            }
                            finally
                            {
                                if (!isRace) activeBlockCts.TryRemove(block.Index, out _);
                                blockCts.Dispose();
                            }
                        }
                    }, ct));
                }
            }

            await Task.WhenAll(workers).ConfigureAwait(false);
            fileHandle.Dispose();

            if (ct.IsCancellationRequested)
            {
                if (item.Status == DownloadStatus.Downloading) item.Status = DownloadStatus.Paused;
                SaveState();
                NotifyChanged(force: true);
                return;
            }

            var allDone = item.Blocks.All(b => b.Status == BlockStatus.Completed);
            if (allDone)
            {
                if (File.Exists(item.PartPath))
                    File.Move(item.PartPath, item.DestinationPath, overwrite: true);
                lock (item.Sync)
                {
                    item.Status = DownloadStatus.Completed;
                    item.CompletedAt = DateTimeOffset.UtcNow;
                    item.AggregateSpeedBytesPerSec = 0;
                    item.EtaSeconds = 0;
                    item.SpeedByAdapter.Clear();
                    if (item.TotalBytes > 0) item.DownloadedBytes = item.TotalBytes;
                }
            }
            else
            {
                item.Status = DownloadStatus.Failed;
                item.Error = "Some blocks could not be completed. Click Retry or Replace URL.";
            }
        }
        catch (OperationCanceledException)
        {
            if (item.Status is DownloadStatus.Downloading or DownloadStatus.Probing)
                item.Status = DownloadStatus.Paused;
        }
        catch (Exception ex)
        {
            item.Status = DownloadStatus.Failed;
            item.Error = ex.GetBaseException().Message;
        }
        finally
        {
            item.AggregateSpeedBytesPerSec = 0;
            item.EtaSeconds = null;
            item.SpeedByAdapter.Clear();
            SaveState();
            NotifyChanged(force: true);
            PumpQueue();
        }
    }

    private static SocketsHttpHandler CreateHandler(Adapter? adapter)
    {
        if (adapter is null)
        {
            return new SocketsHttpHandler
            {
                UseProxy = true,
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 8,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            };
        }

        return new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 8,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = async (context, token) =>
            {
                var host = context.DnsEndPoint.Host;
                var port = context.DnsEndPoint.Port;
                IPAddress? targetIp = IPAddress.TryParse(host, out var parsed) ? parsed : null;
                if (targetIp is null)
                {
                    var addrs = await Dns.GetHostAddressesAsync(host, token).ConfigureAwait(false);
                    var hasV6 = WindowsNetwork.HasGlobalIPv6(adapter);
                    targetIp = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                        ?? (hasV6 ? addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetworkV6) : null);
                }
                if (targetIp is null) throw new SocketException((int)SocketError.HostNotFound);
                var sock = await WindowsNetwork.Connect(adapter, targetIp, port, SocketType.Stream, token).ConfigureAwait(false);
                return new NetworkStream(sock, ownsSocket: true);
            }
        };
    }

    private static string? ExtractDispositionFile(HttpResponseMessage resp)
    {
        if (resp.Content.Headers.TryGetValues("Content-Disposition", out var vals))
        {
            foreach (var v in vals)
            {
                var parsed = DownloadFileNaming.ParseContentDisposition(v);
                if (!string.IsNullOrWhiteSpace(parsed)) return parsed;
            }
        }
        return null;
    }

    private void SaveState()
    {
        if (!persist) return;
        try
        {
            DownloadItem[] snap;
            lock (listLock) snap = items.Take(100).ToArray();
            JsonFile.Write(Preferences.DownloadsState, snap);
        }
        catch { }
    }

    private void NotifyChanged(bool force)
    {
        var now = Stopwatch.GetTimestamp();
        if (!force && Stopwatch.GetElapsedTime(lastNotifyTicks).TotalMilliseconds < 250) return;
        lastNotifyTicks = now;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var item in Snapshot())
        {
            try { item.Cts?.Cancel(); } catch { }
            try { item.Cts?.Dispose(); } catch { }
        }
        SaveState();
    }
}
