using System.Net;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed record Readout(Adapter Adapter, Quality? Quality);
internal sealed record MonitorSnapshot(Readout[] Networks, string? Active, string RouteStatus,
    Dictionary<int, uint[]> Preferred, bool Overlay, bool OverlayManaged = false);

internal sealed class Monitoring(WindowsNetwork windows) : IDisposable
{
    private sealed class Track(string id, string topology)
    {
        internal readonly QualityWindow Window = new(id);
        internal readonly string Topology = topology;
        internal DateTimeOffset LastSpeed;
        internal (DateTimeOffset At, double Mbps)? Speed;
        internal Task<double?>? Pending;
    }

    private readonly Dictionary<string, Track> history = [];
    private readonly CancellationTokenSource speedLifetime = new();

    internal async Task<MonitorSnapshot> Read(Settings settings, bool paused, CancellationToken token)
    {
        var adapters = WindowsNetwork.Discover(windows.Read());
        foreach (var id in history.Keys.Where(id => !adapters.Any(adapter => adapter.Id == id && adapter.Eligible)).ToArray())
            history.Remove(id);
        var route = Preferred(settings, adapters);
        var finished = await Task.WhenAll(adapters.Where(adapter => adapter.Physical)
            .Select(adapter => Sample(adapter, settings, paused, token))).ConfigureAwait(false);
        var priorities = settings.Priority;
        return new(finished.OrderBy(item =>
        {
            var rank = priorities.IndexOf(item.Adapter.Id);
            return rank < 0 ? int.MaxValue : rank;
        }).ThenBy(item => item.Adapter.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            route.Active, route.Message, route.Paths, route.Overlay, route.OverlayManaged);
    }

    private Task<Readout> Sample(Adapter adapter, Settings settings, bool paused, CancellationToken token)
    {
        var options = settings.Adapters.GetValueOrDefault(adapter.Id) ?? new();
        if (paused || !adapter.Eligible || options.Excluded) return Task.FromResult(new Readout(adapter, null));
        var topology = string.Join('|', adapter.Addresses.Select(address => address.ToString())
            .Concat(adapter.Routes.Select(route => route.Key.Gateway)).Order(StringComparer.Ordinal));
        if (!history.TryGetValue(adapter.Id, out var track) || topology != track.Topology)
            history[adapter.Id] = track = new(adapter.Id, topology);
        return SampleActive(adapter, settings, options, track, token);
    }

    private async Task<Readout> SampleActive(Adapter adapter, Settings settings, AdapterSettings options, Track track,
        CancellationToken token)
    {
        var sample = await Probes.Health(adapter, settings, token).ConfigureAwait(false);
        var speedEnabled = settings.SpeedEnabled && !options.DisableSpeed;
        if (!speedEnabled) track.Speed = null;
        if (track.Pending is { IsCompleted: true } pending)
        {
            var result = await pending.ConfigureAwait(false);
            track.Speed = speedEnabled && result.HasValue ? (DateTimeOffset.UtcNow, result.Value) : null;
            track.Pending = null;
        }
        if (speedEnabled && sample.Https > 0 && track.Pending is null &&
            (sample.At - track.LastSpeed).TotalSeconds >= settings.SpeedIntervalSeconds)
        {
            track.LastSpeed = sample.At;
            track.Pending = Probes.Speed(adapter, settings, sample.IPv4, sample.IPv6, speedLifetime.Token);
        }

        return new(adapter, track.Window.Add(settings, sample, track.Speed));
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
            .MinBy(adapter => adapter.Routes.Where(route => route.Key.Family == family)
                .Min(route => (ulong)route.InterfaceMetric + route.Metric));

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
    }
}
