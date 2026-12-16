using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using NetSwitch.Core;

namespace NetSwitch;

internal static class Program
{
    internal static readonly uint WakeMessage = RegisterWindowMessage("NetSwitch.ShowDashboard.v1");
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
                PostMessage((IntPtr)0xFFFF, WakeMessage, IntPtr.Zero, IntPtr.Zero);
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
            Probes.RoutableEndpoints(adapter, settings)
            .Select(async endpoint =>
            {
                var constrained = WindowsNetwork.Best(endpoint.Address, adapter.Index);
                var preferred = WindowsNetwork.Best(endpoint.Address);
                var check = await Probes.Reach(adapter, endpoint, settings.TimeoutMs, CancellationToken.None);
                return new { adapter.Name, adapter.Index, Destination = endpoint.Address.ToString(),
                    ConstrainedIndex = constrained?.Index, OrdinaryIndex = preferred?.Index,
                    Source = constrained?.Source.ToString(), SocketBoundAndConnected = check.Tcp, check.Https, check.Detail };
            })));
        var diagInput = new DiagnosticsInput(
            settings,
            snapshot.Networks.Select(item => new AdapterDiagnosticInput(
                item.Adapter.Id,
                item.Adapter.NetworkName ?? item.Adapter.Name,
                item.Adapter.Name,
                item.Adapter.Kind,
                item.Adapter.Up,
                item.Adapter.Eligible,
                settings.Adapters.GetValueOrDefault(item.Adapter.Id)?.Excluded ?? false,
                WindowsNetwork.HasGlobalIPv6(item.Adapter),
                item.Adapter.Routes.Any(route => route.Key.Family == 23),
                item.Adapter.Routes.Where(route => route.Key.Family == 2).Select(route => route.Key.Gateway).ToArray(),
                item.Quality,
                item.Probes)).ToArray(),
            snapshot.Active,
            snapshot.Overlay,
            snapshot.OverlayManaged,
            snapshot.RouteStatus,
            File.Exists(Preferences.Journal),
            [],
            DateTimeOffset.UtcNow);
        var findings = DiagnosticsAnalyzer.Analyze(diagInput);
        File.WriteAllText(destination, JsonSerializer.Serialize(new
        {
            At = DateTimeOffset.UtcNow, ElapsedMs = runtime.ElapsedMilliseconds,
            snapshot.RouteStatus, snapshot.Overlay, snapshot.OverlayManaged, snapshot.Preferred,
            Routes = routes.Select(route => new
            {
                Adapter = adapters.FirstOrDefault(adapter => adapter.Id == route.Key.AdapterId)?.Name,
                route.Key.Family, route.Key.Gateway, route.Metric, route.InterfaceMetric, route.AutomaticMetric
            }),
            Connections = snapshot.Networks.Select(item => new
            {
                item.Adapter.Name, item.Adapter.NetworkName, item.Adapter.Kind, item.Adapter.Index, item.Adapter.Eligible,
                HasGlobalIPv6 = WindowsNetwork.HasGlobalIPv6(item.Adapter), item.Quality, item.Probes
            }),
            Checks = checks,
            Findings = findings
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
}
