using System.Globalization;

namespace NetSwitch.Core;

public enum UsageRange { Today, Days7, Days30, AllTime }

public sealed record DailyUsageEntry(string Date, string AdapterId, string AdapterName, long RxBytes, long TxBytes)
{
    public long TotalBytes => RxBytes + TxBytes;
}

public sealed record AdapterUsageSummary(string AdapterId, string AdapterName, long RxBytes, long TxBytes)
{
    public long TotalBytes => RxBytes + TxBytes;
}

public sealed class UsageHistoryStore
{
    private readonly Dictionary<(string Date, string AdapterId), DailyUsageEntry> entries = [];

    public UsageHistoryStore(IEnumerable<DailyUsageEntry>? seed = null)
    {
        if (seed is null) return;
        foreach (var e in seed)
        {
            if (string.IsNullOrWhiteSpace(e.Date) || string.IsNullOrWhiteSpace(e.AdapterId)) continue;
            entries[(e.Date, e.AdapterId)] = e;
        }
    }

    public void Record(string adapterId, string adapterName, long deltaRx, long deltaTx, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(adapterId)) return;
        var rx = Math.Max(0L, deltaRx);
        var tx = Math.Max(0L, deltaTx);
        if (rx == 0 && tx == 0) return;

        var date = now.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var key = (date, adapterId);
        if (entries.TryGetValue(key, out var existing))
            entries[key] = existing with { AdapterName = adapterName, RxBytes = existing.RxBytes + rx, TxBytes = existing.TxBytes + tx };
        else
            entries[key] = new DailyUsageEntry(date, adapterId, adapterName, rx, tx);
    }

    public long TotalBytes(string adapterId, UsageRange range, DateTimeOffset now)
    {
        var cutoff = CutoffDate(range, now);
        long total = 0;
        foreach (var entry in entries.Values)
        {
            if (!string.Equals(entry.AdapterId, adapterId, StringComparison.Ordinal)) continue;
            if (cutoff is null || string.CompareOrdinal(entry.Date, cutoff) >= 0)
                total += entry.TotalBytes;
        }
        return total;
    }

    public AdapterUsageSummary[] AdapterSummary(UsageRange range, DateTimeOffset now)
    {
        var cutoff = CutoffDate(range, now);
        var grouped = new Dictionary<string, (string Name, long Rx, long Tx)>(StringComparer.Ordinal);
        foreach (var entry in entries.Values)
        {
            if (cutoff is not null && string.CompareOrdinal(entry.Date, cutoff) < 0) continue;
            if (grouped.TryGetValue(entry.AdapterId, out var cur))
                grouped[entry.AdapterId] = (entry.AdapterName, cur.Rx + entry.RxBytes, cur.Tx + entry.TxBytes);
            else
                grouped[entry.AdapterId] = (entry.AdapterName, entry.RxBytes, entry.TxBytes);
        }
        return grouped.Select(p => new AdapterUsageSummary(p.Key, p.Value.Name, p.Value.Rx, p.Value.Tx))
            .OrderByDescending(x => x.TotalBytes).ToArray();
    }

    public void Prune(DateTimeOffset now, int keepDays = 90)
    {
        var cutoff = now.ToLocalTime().AddDays(-Math.Max(1, keepDays)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var key in entries.Keys.Where(k => string.CompareOrdinal(k.Date, cutoff) < 0).ToArray())
            entries.Remove(key);
    }

    public void Clear() => entries.Clear();

    public DailyUsageEntry[] Export() => entries.Values.OrderBy(e => e.Date, StringComparer.Ordinal).ToArray();

    internal static string? CutoffDate(UsageRange range, DateTimeOffset now)
    {
        var local = now.ToLocalTime().Date;
        return range switch
        {
            UsageRange.Today => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            UsageRange.Days7 => local.AddDays(-6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            UsageRange.Days30 => local.AddDays(-29).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => null
        };
    }
}

public sealed record AppUsageEntry(string Date, string AdapterId, string AdapterName, string AppName, long RxBytes, long TxBytes)
{
    public long TotalBytes => RxBytes + TxBytes;
}

public sealed record AppUsageRow(string AppName, long RxBytes, long TxBytes, long TotalBytes, double SharePercent, int NetworkCount);

public sealed class AppUsageStore
{
    private readonly Dictionary<(string Date, string AdapterId, string AppName), AppUsageEntry> entries = [];

    public AppUsageStore(IEnumerable<AppUsageEntry>? seed = null)
    {
        if (seed is null) return;
        foreach (var e in seed)
        {
            if (string.IsNullOrWhiteSpace(e.Date) || string.IsNullOrWhiteSpace(e.AdapterId) || string.IsNullOrWhiteSpace(e.AppName))
                continue;
            entries[(e.Date, e.AdapterId, e.AppName)] = e;
        }
    }

    public void Record(string adapterId, string adapterName, string appName, long deltaRx, long deltaTx, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(adapterId) || string.IsNullOrWhiteSpace(appName)) return;
        var rx = Math.Max(0L, deltaRx);
        var tx = Math.Max(0L, deltaTx);
        if (rx == 0 && tx == 0) return;

        var date = now.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var key = (date, adapterId, appName);
        if (entries.TryGetValue(key, out var existing))
            entries[key] = existing with { AdapterName = adapterName, RxBytes = existing.RxBytes + rx, TxBytes = existing.TxBytes + tx };
        else
            entries[key] = new AppUsageEntry(date, adapterId, adapterName, appName, rx, tx);
    }

    public AppUsageRow[] Query(UsageRange range, string? adapterIdFilter, DateTimeOffset now)
    {
        var cutoff = UsageHistoryStore.CutoffDate(range, now);
        var byApp = new Dictionary<string, (long Rx, long Tx, HashSet<string> Networks)>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in entries.Values)
        {
            if (cutoff is not null && string.CompareOrdinal(e.Date, cutoff) < 0) continue;
            if (!string.IsNullOrWhiteSpace(adapterIdFilter) &&
                !string.Equals(e.AdapterId, adapterIdFilter, StringComparison.Ordinal))
                continue;

            if (!byApp.TryGetValue(e.AppName, out var acc))
            {
                acc = (0, 0, new HashSet<string>(StringComparer.Ordinal));
            }
            acc.Rx += e.RxBytes;
            acc.Tx += e.TxBytes;
            acc.Networks.Add(e.AdapterId);
            byApp[e.AppName] = acc;
        }

        long grandTotal = 0;
        foreach (var v in byApp.Values) grandTotal += v.Rx + v.Tx;
        if (grandTotal <= 0) return [];

        return byApp.Select(pair =>
        {
            var tot = pair.Value.Rx + pair.Value.Tx;
            var pct = 100.0 * tot / grandTotal;
            return new AppUsageRow(pair.Key, pair.Value.Rx, pair.Value.Tx, tot, pct, pair.Value.Networks.Count);
        }).OrderByDescending(r => r.TotalBytes).ToArray();
    }

    public (string Id, string Name)[] KnownAdapters() =>
        entries.Values
            .GroupBy(e => e.AdapterId, StringComparer.Ordinal)
            .Select(g => (g.Key, g.Last().AdapterName))
            .OrderBy(x => x.AdapterName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

    public void Prune(DateTimeOffset now, int keepDays = 90)
    {
        var cutoff = now.ToLocalTime().AddDays(-Math.Max(1, keepDays)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var key in entries.Keys.Where(k => string.CompareOrdinal(k.Date, cutoff) < 0).ToArray())
            entries.Remove(key);
    }

    public void Clear() => entries.Clear();

    public AppUsageEntry[] Export() => entries.Values.OrderBy(e => e.Date, StringComparer.Ordinal).ToArray();
}

public sealed record SpikeAlert(string AppName, double MbPerSec, string AdapterName, DateTimeOffset At);

public sealed class SpikeDetector
{
    private readonly Dictionary<string, DateTimeOffset> lastAlertByApp = new(StringComparer.OrdinalIgnoreCase);

    public SpikeAlert? Evaluate(
        string adapterName,
        IReadOnlyDictionary<string, (long Rx, long Tx)> appDeltas,
        double intervalSeconds,
        double thresholdMbPerSec,
        DateTimeOffset now,
        int cooldownSeconds = 60)
    {
        if (intervalSeconds <= 0.1 || thresholdMbPerSec <= 0 || appDeltas.Count == 0) return null;
        string? topApp = null;
        double topMbPerSec = 0;
        foreach (var (app, (rx, tx)) in appDeltas)
        {
            var mbps = (rx + tx) / (1024.0 * 1024.0) / intervalSeconds;
            if (mbps >= thresholdMbPerSec && mbps > topMbPerSec)
            {
                topMbPerSec = mbps;
                topApp = app;
            }
        }
        if (topApp is null) return null;
        if (lastAlertByApp.TryGetValue(topApp, out var prev) && (now - prev).TotalSeconds < cooldownSeconds)
            return null;
        lastAlertByApp[topApp] = now;
        return new SpikeAlert(topApp, topMbPerSec, adapterName, now);
    }
}

public enum UptimeState { Unknown, Healthy, Degraded, Offline }

public sealed record UptimeBucket(long BucketIndex, UptimeState State);

public sealed record UptimeAdapterRecord(string AdapterId, UptimeBucket[] Buckets);

public sealed record UptimeSummary(double UptimePercent, int OutageCount, int TotalSamples, UptimeState[] Timeline);

public sealed class UptimeTracker
{
    private const int BucketMinutes = 5;
    private const int MaxBuckets24h = 288;
    private readonly Dictionary<string, Dictionary<long, UptimeState>> data = new(StringComparer.Ordinal);

    public UptimeTracker(IEnumerable<UptimeAdapterRecord>? seed = null)
    {
        if (seed is null) return;
        foreach (var rec in seed)
        {
            if (string.IsNullOrWhiteSpace(rec.AdapterId) || rec.Buckets is null) continue;
            data[rec.AdapterId] = rec.Buckets.ToDictionary(b => b.BucketIndex, b => b.State);
        }
    }

    public static long ToBucket(DateTimeOffset at) => at.ToUnixTimeSeconds() / (BucketMinutes * 60L);

    public void Record(string adapterId, Health? health, bool up, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(adapterId)) return;
        var state = !up || health == Health.Offline ? UptimeState.Offline
            : health is Health.Excellent or Health.Good ? UptimeState.Healthy
            : health is Health.Fair or Health.Poor or Health.Recovering ? UptimeState.Degraded
            : UptimeState.Unknown;

        var bucket = ToBucket(now);
        if (!data.TryGetValue(adapterId, out var map))
            data[adapterId] = map = [];

        // Keep worst severity within the same 5-minute bucket so brief outages are visible.
        if (!map.TryGetValue(bucket, out var existing) || Severity(state) >= Severity(existing))
            map[bucket] = state;

        var minBucket = bucket - MaxBuckets24h;
        foreach (var old in map.Keys.Where(k => k < minBucket).ToArray())
            map.Remove(old);
    }

    public UptimeSummary Summarize(string adapterId, DateTimeOffset now, int timelineSlots = 48)
    {
        var currentBucket = ToBucket(now);
        var startBucket = currentBucket - MaxBuckets24h + 1;
        var slots = Math.Max(8, timelineSlots);
        var timeline = new UptimeState[slots];
        if (!data.TryGetValue(adapterId, out var map) || map.Count == 0)
            return new UptimeSummary(0, 0, 0, timeline);

        var total = 0;
        var upCount = 0;
        var outages = 0;
        var prevOffline = false;
        var bucketsPerSlot = Math.Max(1, MaxBuckets24h / slots);

        for (var i = 0; i < MaxBuckets24h; i++)
        {
            var b = startBucket + i;
            if (!map.TryGetValue(b, out var st) || st == UptimeState.Unknown) continue;
            total++;
            if (st is UptimeState.Healthy or UptimeState.Degraded) upCount++;
            if (st == UptimeState.Offline && !prevOffline) outages++;
            prevOffline = st == UptimeState.Offline;

            var slot = Math.Min(slots - 1, i / bucketsPerSlot);
            if (Severity(st) > Severity(timeline[slot])) timeline[slot] = st;
        }

        var pct = total > 0 ? 100.0 * upCount / total : 0;
        return new UptimeSummary(pct, outages, total, timeline);
    }

    public UptimeAdapterRecord[] Export() =>
        data.Select(p => new UptimeAdapterRecord(p.Key, p.Value.OrderBy(k => k.Key).Select(k => new UptimeBucket(k.Key, k.Value)).ToArray())).ToArray();

    private static int Severity(UptimeState state) => state switch
    {
        UptimeState.Offline => 3,
        UptimeState.Degraded => 2,
        UptimeState.Healthy => 1,
        _ => 0
    };
}

public sealed record BufferbloatResult(double IdleMs, double LoadedMs, double DeltaMs, string Grade, string Summary);

public static class BufferbloatGrader
{
    public static BufferbloatResult Evaluate(double idleMs, double loadedMs)
    {
        var idle = Math.Max(0, idleMs);
        var loaded = Math.Max(idle, loadedMs);
        var delta = Math.Max(0, loaded - idle);
        var (grade, summary) = delta switch
        {
            < 5 => ("A+", "Virtually zero latency increase under load — ideal for gaming & calls."),
            < 20 => ("A", "Minimal bufferbloat — smooth voice/video and gaming under load."),
            < 50 => ("B", "Low bufferbloat — responsive for most daily tasks."),
            < 100 => ("C", "Noticeable latency spike during downloads."),
            < 200 => ("D", "High bufferbloat — downloads will cause lag in games and calls."),
            _ => ("F", "Severe bufferbloat — enable SQM/QoS on your router or switch links.")
        };
        return new BufferbloatResult(idle, loaded, delta, grade, summary);
    }
}

public static class LocationProfileMatcher
{
    public static LocationProfile? Match(IEnumerable<LocationProfile> profiles, string? ssid, string? gateway)
    {
        foreach (var profile in profiles)
        {
            if (!profile.Enabled || string.IsNullOrWhiteSpace(profile.MatchSsidOrGateway)) continue;
            var token = profile.MatchSsidOrGateway.Trim();
            if (!string.IsNullOrWhiteSpace(ssid) && ssid.Contains(token, StringComparison.OrdinalIgnoreCase))
                return profile;
            if (!string.IsNullOrWhiteSpace(gateway) && string.Equals(gateway.Trim(), token, StringComparison.OrdinalIgnoreCase))
                return profile;
        }
        return null;
    }
}
