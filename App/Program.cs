using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using NetSwitch.Core;

namespace NetSwitch;

internal static class Program
{
    internal static bool Elevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--diagnose", _] or ["--diagnose", _, _])
        {
            try
            {
                var options = args.Length == 3 ? Preferences.Validate(JsonFile.Read<Settings>(args[2]) ?? new()) : new Settings();
                Diagnose(args[1], options with { SpeedEnabled = false }).GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception error) { File.WriteAllText(args[1], error.ToString()); return 1; }
        }

        ApplicationConfiguration.Initialize();
        using var identity = WindowsIdentity.GetCurrent();
        using var instance = new Mutex(false, $@"Global\NetSwitch-{identity.User!.Value}");
        bool acquired;
        try { acquired = instance.WaitOne(args.Contains("--handoff") ? 10000 : 0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired)
        {
            if (!args.Contains("--tray"))
                MessageBox.Show("NetSwitch is already running. Open it from the notification area.", "NetSwitch");
            return 2;
        }
        try
        {
            var soak = args is ["--soak", var report, var duration] && int.TryParse(duration, out var seconds) &&
                seconds is >= 5 and <= 3600 ? new Soak(report, seconds) : null;
            using var form = new Dashboard(soak is not null || args.Contains("--tray"), args.Contains("--arm"),
                args.Contains("--restore"), soak);
            Application.Run(form);
            return 0;
        }
        finally { instance.ReleaseMutex(); }
    }

    private static async Task Diagnose(string destination, Settings settings)
    {
        var runtime = Stopwatch.StartNew();
        var native = new WindowsNetwork();
        var routes = native.Read();
        var adapters = WindowsNetwork.Discover(routes);
        using var monitor = new Monitoring(native);
        var snapshot = await monitor.Read(settings, false, CancellationToken.None);
        var checks = await Task.WhenAll(adapters.Where(adapter => adapter.Eligible).SelectMany(adapter =>
            Probes.Endpoints(settings).Where(endpoint =>
                adapter.Routes.Any(route => route.Key.Family == (int)endpoint.Address.AddressFamily))
            .Select(async endpoint =>
            {
                var constrained = WindowsNetwork.Best(endpoint.Address, adapter.Index);
                var preferred = WindowsNetwork.Best(endpoint.Address);
                var check = await Probes.Reach(adapter, endpoint, settings.TimeoutMs, CancellationToken.None);
                return new { adapter.Name, adapter.Index, Destination = endpoint.Address.ToString(),
                    ConstrainedIndex = constrained?.Index, OrdinaryIndex = preferred?.Index,
                    Source = constrained?.Source.ToString(), SocketBoundAndConnected = check.Tcp, check.Https, check.Detail };
            })));
        File.WriteAllText(destination, JsonSerializer.Serialize(new
        {
            At = DateTimeOffset.UtcNow, ElapsedMs = runtime.ElapsedMilliseconds,
            snapshot.RouteStatus, snapshot.Preferred, Routes = routes.Select(route => new
            {
                Adapter = adapters.FirstOrDefault(adapter => adapter.Id == route.Key.AdapterId)?.Name,
                route.Key.Family, route.Key.Gateway, route.Metric, route.InterfaceMetric
            }),
            Connections = snapshot.Networks.Select(item => new
            {
                item.Adapter.Name, item.Adapter.NetworkName, item.Adapter.Kind, item.Adapter.Index, item.Adapter.Eligible, item.Quality
            }),
            Checks = checks
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
