using System.Net;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed record Readout(
    Adapter Adapter,
    Quality? Quality,
    ProbeEndpointSnapshot[] Probes,
    double?[] LatencyHistory,
    TrafficSnapshot? Traffic = null);

internal sealed record MonitorSnapshot(
    Readout[] Networks,
    string? Active,
    string RouteStatus,
    Dictionary<int, uint[]> Preferred,
    bool Overlay,
    bool OverlayManaged = false);

internal sealed class Monitoring(WindowsNetwork windows) : IDisposable
{
    private const int SparklineCapacity = 30;

    private sealed class Track(string id, string topology, DateTimeOffset initialSpeedReady)
    {
        internal readonly QualityWindow Window = new(id);
        internal readonly string Topology = topology;
        internal readonly Queue<double?> Latencies = new(SparklineCapacity + 1);
        internal DateTimeOffset LastSpeed = initialSpeedReady;
        internal (DateTimeOffset At, double Mbps)? Speed;
        internal Task<double?>? Pending;
    }

    private readonly Dictionary<string, Track> history = [];
    private readonly TrafficTracker trafficTracker = new();
    private readonly CancellationTokenSource speedLifetime = new();
    private readonly SemaphoreSlim speedGate = new(1, 1);
    private int staggerCounter;

    internal async Task<MonitorSnapshot> Read(Settings settings, bool paused, CancellationToken token)
    {
        var adapters = WindowsNetwork.Discover(windows.Read());
        var counters = WindowsNetwork.ReadAllByteCounters();
        var now = DateTimeOffset.UtcNow;
        var trafficByAdapter = new Dictionary<string, TrafficSnapshot>(StringComparer.Ordinal);
        foreach (var adapter in adapters.Where(a => a.Physical))
        {
            if (counters.TryGetValue(adapter.Id, out var c))
                trafficByAdapter[adapter.Id] = trafficTracker.Update(adapter.Id, c.Rx, c.Tx, now);
        }
        foreach (var id in history.Keys.Where(id => !adapters.Any(adapter => adapter.Id == id && adapter.Eligible)).ToArray())
            history.Remove(id);
        var route = Preferred(settings, adapters);
        var finished = await Task.WhenAll(adapters.Where(adapter => adapter.Physical)
            .Select(adapter => Sample(adapter, settings, paused, trafficByAdapter.GetValueOrDefault(adapter.Id), token))).ConfigureAwait(false);
        var priorities = settings.Priority;
        return new(finished.OrderBy(item =>
        {
            var rank = priorities.IndexOf(item.Adapter.Id);
            return rank < 0 ? int.MaxValue : rank;
        }).ThenBy(item => item.Adapter.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            route.Active, route.Message, route.Paths, route.Overlay, route.OverlayManaged);
    }

    private Task<Readout> Sample(Adapter adapter, Settings settings, bool paused, TrafficSnapshot? traffic, CancellationToken token)
    {
        var options = settings.Adapters.GetValueOrDefault(adapter.Id) ?? new();
        if (paused || !adapter.Eligible || options.Excluded)
            return Task.FromResult(new Readout(adapter, null, [], [], traffic));
        var topology = string.Join('|', adapter.Addresses.Select(address => address.ToString())
            .Concat(adapter.Routes.Select(route => route.Key.Gateway)).Order(StringComparer.Ordinal));
        if (!history.TryGetValue(adapter.Id, out var track) || topology != track.Topology)
        {
            // Stagger first speed test across adapters so they never saturate a shared router at startup.
            var staggerSeconds = 6 + (staggerCounter++ % 6) * 8;
            var initialLastSpeed = DateTimeOffset.UtcNow.AddSeconds(-settings.SpeedIntervalSeconds + staggerSeconds);
            history[adapter.Id] = track = new(adapter.Id, topology, initialLastSpeed);
        }
        return SampleActive(adapter, settings, options, track, traffic, token);
    }

    private async Task<Readout> SampleActive(Adapter adapter, Settings settings, AdapterSettings options, Track track,
        TrafficSnapshot? traffic, CancellationToken token)
    {
        var outcome = await Probes.HealthDetailed(adapter, settings, token).ConfigureAwait(false);
        var sample = outcome.Cycle;
        var capStatus = DataCapEvaluator.Evaluate(traffic?.SessionTotalBytes ?? 0, options.DataCapMb);
        var speedEnabled = settings.SpeedEnabled && !options.DisableSpeed && capStatus.State != DataCapState.Exceeded;
        if (!speedEnabled) track.Speed = null;
        if (track.Pending is { IsCompleted: true } pending)
        {
            var result = await pending.ConfigureAwait(false);
            track.Speed = speedEnabled && result.HasValue ? (DateTimeOffset.UtcNow, result.Value) : null;
            track.Pending = null;
        }
        if (speedEnabled && sample.Https > 0 && track.Pending is null &&
            (sample.At - track.LastSpeed).TotalSeconds >= settings.SpeedIntervalSeconds &&
            speedGate.Wait(0))
        {
            track.LastSpeed = sample.At;
            track.Pending = RunSerializedSpeed(adapter, settings, sample.IPv4, sample.IPv6);
        }

        var quality = track.Window.Add(settings, sample, track.Speed);
        track.Latencies.Enqueue(sample.Https > 0 && sample.RoundTrips.Length > 0 ? sample.RoundTrips.Average() : null);
        while (track.Latencies.Count > SparklineCapacity) track.Latencies.Dequeue();

        return new(adapter, quality, outcome.Endpoints, track.Latencies.ToArray(), traffic);
    }

    internal async Task<double?> RunSpeedCheckNow(Adapter adapter, Settings settings, bool ipv4, bool ipv6, CancellationToken token)
    {
        if (!await speedGate.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false)) return null;
        try
        {
            var result = await Probes.Speed(adapter, settings, ipv4, ipv6, token).ConfigureAwait(false);
            if (result.HasValue && history.TryGetValue(adapter.Id, out var track))
            {
                track.LastSpeed = DateTimeOffset.UtcNow;
                track.Speed = (track.LastSpeed, result.Value);
            }
            return result;
        }
        finally
        {
            try { speedGate.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private async Task<double?> RunSerializedSpeed(Adapter adapter, Settings settings, bool ipv4, bool ipv6)
    {
        try
        {
            return await Probes.Speed(adapter, settings, ipv4, ipv6, speedLifetime.Token).ConfigureAwait(false);
        }
        finally
        {
            try { speedGate.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private static (string? Active, string Message, Dictionary<int, uint[]> Paths, bool Overlay, bool OverlayManaged) Preferred(Settings settings,
        IReadOnlyList<Adapter> adapters)
    {
        var paths = Probes.Endpoints(settings).GroupBy(endpoint => (int)endpoint.Address.AddressFamily)
            .ToDictionary(group => group.Key, group => group.Select(endpoint => WindowsNetwork.Best(endpoint.Address))
                .Where(route => route.HasValue).Select(route => route!.Value.Index).Distinct().ToArray());
        var all = paths.Values.SelectMany(indices => indices).Distinct().ToArray();
        var active = adapters.FirstOrDefault(adapter => adapter.Physical &&
            adapter.Index == paths.GetValueOrDefault(2)?.FirstOrDefault()) ??
            adapters.FirstOrDefault(adapter => adapter.Physical && adapter.Index == paths.GetValueOrDefault(23)?.FirstOrDefault());
        var tunnel = all.Any(index => !adapters.Any(adapter => adapter.Index == index && adapter.Physical));

        var physicalLeader = PhysicalLeader(adapters, 2) ?? PhysicalLeader(adapters, 23);
        var unmanagedDefault = HasUnmanagedDefaultPrecedence(adapters, 2) || HasUnmanagedDefaultPrecedence(adapters, 23);
        var overlayManaged = tunnel && settings.FlClashCompatibility && !unmanagedDefault && physicalLeader is not null;
        if (overlayManaged) active = physicalLeader;

        var message = overlayManaged ? "Proxy/TUN overlay active; managing physical egress priority." :
            tunnel ? "VPN, tunnel, or unmanaged path has precedence for some test destinations." :
            all.Length > 1 ? "IPv4, IPv6, or destination-specific routes use different interfaces." :
            all.Length == 0 ? "Windows reports no route to the configured test destinations." : "Windows routing available.";
        return (active?.Id, message, paths, tunnel, overlayManaged);
    }

    private static Adapter? PhysicalLeader(IReadOnlyList<Adapter> adapters, int family) =>
        adapters.Where(adapter => adapter.Eligible && adapter.Routes.Any(route => route.Key.Family == family))
            .OrderBy(adapter => adapter.Routes.Where(route => route.Key.Family == family)
                .Min(route => (ulong)route.InterfaceMetric + route.Metric))
            .ThenBy(adapter => adapter.Routes.Where(route => route.Key.Family == family)
                .Min(route => route.InterfaceMetric))
            .ThenBy(adapter => adapter.Routes.Where(route => route.Key.Family == family)
                .Min(route => route.Metric))
            .ThenBy(adapter => adapter.Index)
            .FirstOrDefault();

    private static bool HasUnmanagedDefaultPrecedence(IReadOnlyList<Adapter> adapters, int family)
    {
        var physicalBest = adapters.Where(adapter => adapter.Eligible)
            .SelectMany(adapter => adapter.Routes.Where(route => route.Key.Family == family))
            .Select(route => (ulong?)((ulong)route.InterfaceMetric + route.Metric)).Min();
        if (physicalBest is null) return false;
        return adapters.Where(adapter => !adapter.Physical)
            .SelectMany(adapter => adapter.Routes.Where(route => route.Key.Family == family))
            .Any(route => (ulong)route.InterfaceMetric + route.Metric <= physicalBest.Value);
    }

    public void Dispose()
    {
        speedLifetime.Cancel();
        speedLifetime.Dispose();
        speedGate.Dispose();
    }
}
