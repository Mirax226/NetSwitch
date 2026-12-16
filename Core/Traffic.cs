using System.Globalization;
using System.Text;

namespace NetSwitch.Core;

public sealed record TrafficSnapshot(
    double RxBytesPerSec,
    double TxBytesPerSec,
    long SessionRxBytes,
    long SessionTxBytes)
{
    public long SessionTotalBytes => SessionRxBytes + SessionTxBytes;
}

public sealed class TrafficTracker
{
    private sealed class CounterState(long rx, long tx, DateTimeOffset at)
    {
        internal long LastRx = rx;
        internal long LastTx = tx;
        internal DateTimeOffset LastAt = at;
        internal long SessionRx;
        internal long SessionTx;
    }

    private readonly Dictionary<string, CounterState> states = new(StringComparer.Ordinal);

    public TrafficSnapshot Update(string adapterId, long totalRxBytes, long totalTxBytes, DateTimeOffset at)
    {
        var rx = Math.Max(0L, totalRxBytes);
        var tx = Math.Max(0L, totalTxBytes);
        if (!states.TryGetValue(adapterId, out var state))
        {
            states[adapterId] = new CounterState(rx, tx, at);
            return new TrafficSnapshot(0, 0, 0, 0);
        }

        var dt = (at - state.LastAt).TotalSeconds;
        var deltaRx = rx >= state.LastRx ? rx - state.LastRx : 0L;
        var deltaTx = tx >= state.LastTx ? tx - state.LastTx : 0L;
        state.LastRx = rx;
        state.LastTx = tx;
        state.LastAt = at;
        state.SessionRx += deltaRx;
        state.SessionTx += deltaTx;

        var rxRate = dt > 0.05 ? deltaRx / dt : 0;
        var txRate = dt > 0.05 ? deltaTx / dt : 0;
        return new TrafficSnapshot(rxRate, txRate, state.SessionRx, state.SessionTx);
    }

    public void Reset(string? adapterId = null)
    {
        if (adapterId is null) states.Clear();
        else states.Remove(adapterId);
    }
}

public enum DataCapState { Unlimited, Normal, Warning, Exceeded }

public sealed record DataCapStatus(DataCapState State, double UsedMb, double? CapMb, double PercentUsed);

public static class DataCapEvaluator
{
    public static DataCapStatus Evaluate(long sessionTotalBytes, double? capMb)
    {
        var usedMb = Math.Max(0L, sessionTotalBytes) / (1024.0 * 1024.0);
        if (capMb is not { } cap || !double.IsFinite(cap) || cap <= 0)
            return new DataCapStatus(DataCapState.Unlimited, usedMb, null, 0);
        var pct = 100.0 * usedMb / cap;
        var state = pct >= 100.0 ? DataCapState.Exceeded : pct >= 80.0 ? DataCapState.Warning : DataCapState.Normal;
        return new DataCapStatus(state, usedMb, cap, pct);
    }
}

public static class TrafficFormat
{
    public static string Rate(double bytesPerSec)
    {
        if (!double.IsFinite(bytesPerSec) || bytesPerSec <= 0) return "0 B/s";
        if (bytesPerSec < 1024) return $"{bytesPerSec:0} B/s";
        if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024.0:0.#} KB/s";
        return $"{bytesPerSec / (1024.0 * 1024.0):0.##} MB/s";
    }

    public static string Volume(long bytes)
    {
        if (bytes <= 0) return "0 KB";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):0.#} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.##} GB";
    }
}

public sealed record PublicIpInfo(string Ip, string Country, string Colo);

public static class TraceParser
{
    public static PublicIpInfo? Parse(string? traceBody)
    {
        if (string.IsNullOrWhiteSpace(traceBody)) return null;
        string? ip = null, loc = null, colo = null;
        foreach (var rawLine in traceBody.Split('\n'))
        {
            var line = rawLine.Trim();
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq];
            var val = line[(eq + 1)..].Trim();
            if (key == "ip" && val.Length > 0) ip = val;
            else if (key == "loc" && val.Length > 0) loc = val;
            else if (key == "colo" && val.Length > 0) colo = val;
        }
        return ip is null ? null : new PublicIpInfo(ip, loc ?? "—", colo ?? "—");
    }
}

public static class CsvExport
{
    public static string FormatSwitchHistory(IEnumerable<SwitchRecord> records)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Timestamp,Connection,Outcome");
        foreach (var item in records)
        {
            var ts = item.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            sb.Append(Escape(ts)).Append(',').Append(Escape(item.Connection)).Append(',').AppendLine(Escape(item.Outcome));
        }
        return sb.ToString();
    }

    private static string Escape(string? value)
    {
        var text = value ?? "";
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0
            ? $"\"{text.Replace("\"", "\"\"")}\""
            : text;
    }
}
