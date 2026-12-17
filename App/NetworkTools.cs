using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed record GatewayCheckResult(string? GatewayIp, bool Reachable, double? RttMs);
internal sealed record CaptivePortalResult(bool Detected, string? LoginUrl);
internal sealed record ProxyHealthResult(bool Active, bool Reachable, double? RttMs, string Detail);
internal sealed record HopResult(int Hop, string Address, double? RttMs, string Role);
internal sealed record IspBenchmarkRow(
    string AdapterId,
    string Name,
    double? IdleMs,
    double? LoadedMs,
    string BufferbloatGrade,
    double? SpeedMbps,
    double? DnsMs,
    string WatchlistSummary);
internal sealed record OptimizerItem(string Id, string Title, string CurrentState, string Recommendation, bool CanApply, string Severity);
internal sealed record OptimizerJournal(
    DateTimeOffset SavedAt,
    string? AdapterName,
    string[]? OriginalDnsServers,
    string? OriginalTcpAutoTuning);

internal static class NetworkTools
{
    internal static async Task<GatewayCheckResult> PingGatewayAsync(Adapter adapter, int timeoutMs, CancellationToken ct)
    {
        var gw = adapter.Routes.FirstOrDefault(r => r.Key.Family == (int)AddressFamily.InterNetwork &&
            !string.IsNullOrWhiteSpace(r.Key.Gateway) && r.Key.Gateway != "0.0.0.0")?.Key.Gateway;
        if (gw is null) return new(null, false, null);
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(gw, Math.Clamp(timeoutMs, 300, 2000)).WaitAsync(ct).ConfigureAwait(false);
            return reply.Status == IPStatus.Success
                ? new(gw, true, reply.RoundtripTime)
                : new(gw, false, null);
        }
        catch { return new(gw, false, null); }
    }

    internal static async Task<CaptivePortalResult> CheckCaptivePortalAsync(Adapter adapter, int timeoutMs, CancellationToken ct)
    {
        if (!adapter.Eligible) return new(false, null);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Math.Clamp(timeoutMs, 1000, 4000));
        try
        {
            var ip = IPAddress.Parse("23.216.147.64"); // msftconnecttest edge fallback
            try
            {
                var resolved = await Dns.GetHostAddressesAsync("www.msftconnecttest.com", limit.Token).ConfigureAwait(false);
                if (resolved.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) is { } v4) ip = v4;
            }
            catch { }

            using var handler = new SocketsHttpHandler
            {
                UseProxy = false, UseCookies = false, AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.Zero, MaxConnectionsPerServer = 1,
                ConnectCallback = async (_, token) =>
                {
                    var sock = await WindowsNetwork.Connect(adapter, ip, 80, SocketType.Stream, token).ConfigureAwait(false);
                    return new NetworkStream(sock, ownsSocket: true);
                }
            };
            using var client = new HttpClient(handler);
            using var req = new HttpRequestMessage(HttpMethod.Get, "http://www.msftconnecttest.com/connecttest.txt");
            req.Headers.ConnectionClose = true;
            using var resp = await client.SendAsync(req, limit.Token).ConfigureAwait(false);
            var code = (int)resp.StatusCode;
            if (code is >= 300 and < 400)
                return new(true, resp.Headers.Location?.ToString() ?? "http://www.msftconnecttest.com/redirect");
            if (resp.IsSuccessStatusCode)
            {
                var body = (await resp.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false)).Trim();
                if (!string.Equals(body, "Microsoft Connect Test", StringComparison.Ordinal))
                    return new(true, "http://www.msftconnecttest.com/redirect");
            }
            return new(false, null);
        }
        catch { return new(false, null); }
    }

    internal static async Task<ProxyHealthResult> CheckProxyHealthAsync(Settings settings, bool overlayActive, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Math.Clamp(settings.TimeoutMs, 1500, 5000));
        try
        {
            var sw = Stopwatch.StartNew();
            using var handler = new SocketsHttpHandler
            {
                UseProxy = true, UseCookies = false, AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.Zero, MaxConnectionsPerServer = 1
            };
            using var client = new HttpClient(handler);
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.gstatic.com/generate_204");
            req.Headers.ConnectionClose = true;
            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            sw.Stop();
            var ok = (int)resp.StatusCode < 500;
            return new(overlayActive, ok, sw.Elapsed.TotalMilliseconds,
                ok ? $"System/Proxy egress OK ({sw.Elapsed.TotalMilliseconds:0} ms)" : $"HTTP {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            return new(overlayActive, false, null, ex is OperationCanceledException ? "Proxy/System timeout" : ex.GetBaseException().Message);
        }
    }

    internal static async Task<DnsBenchmarkResult[]> BenchmarkDnsAsync(
        Adapter adapter,
        IEnumerable<DnsPreset> presets,
        int timeoutMs,
        CancellationToken ct)
    {
        var tasks = presets.Select(async preset =>
        {
            if (!IPAddress.TryParse(preset.PrimaryV4, out var ip))
                return new DnsBenchmarkResult(preset, false, null, null, 0, 2);

            var times = new List<double>(2);
            for (var i = 0; i < 2; i++)
            {
                ct.ThrowIfCancellationRequested();
                var ms = await Probes.DnsTimedAsync(adapter, ip, Math.Clamp(timeoutMs, 800, 2500), ct).ConfigureAwait(false);
                if (ms.HasValue) times.Add(ms.Value);
            }
            return times.Count > 0
                ? new DnsBenchmarkResult(preset, true, times.Average(), times.Min(), times.Count, 2)
                : new DnsBenchmarkResult(preset, false, null, null, 0, 2);
        });
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return DnsCatalog.Rank(results);
    }

    internal static (bool Ok, string Message) ApplyAdapterDns(Adapter adapter, DnsPreset? preset)
    {
        if (!Program.Elevated)
            return (false, "Administrator access is required to change Windows DNS settings.");

        var safeName = adapter.Name.Replace("\"", "");
        if (preset is null)
        {
            var (ok, output) = RunProcess("netsh", $"interface ip set dns name=\"{safeName}\" source=dhcp");
            FlushDns();
            return ok ? (true, $"Reset DNS on {adapter.Name} to Automatic (DHCP).") : (false, output);
        }

        var (ok1, out1) = RunProcess("netsh", $"interface ip set dns name=\"{safeName}\" static {preset.PrimaryV4} primary validate=no");
        if (!ok1) return (false, out1);
        if (!string.IsNullOrWhiteSpace(preset.SecondaryV4))
            RunProcess("netsh", $"interface ip add dns name=\"{safeName}\" {preset.SecondaryV4} index=2 validate=no");
        FlushDns();
        return (true, $"Applied {preset.Name} DNS ({preset.PrimaryV4}) to {adapter.Name}.");
    }

    internal static bool FlushDns()
    {
        var (ok, _) = RunProcess("ipconfig", "/flushdns");
        return ok;
    }

    internal static async Task<BufferbloatResult?> RunBufferbloatAsync(Adapter adapter, Settings settings, CancellationToken ct)
    {
        if (!adapter.Eligible) return null;
        var endpoints = Probes.RoutableEndpoints(adapter, settings);
        var endpoint = endpoints.FirstOrDefault();
        if (endpoint is null) return null;

        var idleSamples = new List<double>(3);
        for (var i = 0; i < 3; i++)
        {
            var r = await Probes.Reach(adapter, endpoint, Math.Min(2500, settings.TimeoutMs), ct).ConfigureAwait(false);
            if (r.Https && r.Rtt > 0) idleSamples.Add(r.Rtt);
        }
        if (idleSamples.Count == 0) return null;

        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var loadSettings = settings.DeepCopy() with { SpeedBytes = Math.Max(settings.SpeedBytes, 524288) };
        var loadTask = Probes.Speed(adapter, loadSettings, true, false, loadCts.Token);

        var loadedSamples = new List<double>(3);
        for (var i = 0; i < 3; i++)
        {
            await Task.Delay(120, ct).ConfigureAwait(false);
            var r = await Probes.Reach(adapter, endpoint, Math.Min(3000, settings.TimeoutMs), ct).ConfigureAwait(false);
            if (r.Https && r.Rtt > 0) loadedSamples.Add(r.Rtt);
        }
        loadCts.Cancel();
        try { await loadTask.ConfigureAwait(false); } catch { }

        var idleMs = idleSamples.Average();
        var loadedMs = loadedSamples.Count > 0 ? loadedSamples.Average() : idleMs;
        return BufferbloatGrader.Evaluate(idleMs, loadedMs);
    }

    internal static async Task<IspBenchmarkRow[]> RunIspBenchmarkAsync(
        IEnumerable<Adapter> adapters,
        Func<Adapter, string> displayName,
        Settings settings,
        CancellationToken ct)
    {
        var eligible = adapters.Where(a => a.Physical && a.Eligible).ToArray();
        var rows = new List<IspBenchmarkRow>(eligible.Length);

        foreach (var adapter in eligible)
        {
            ct.ThrowIfCancellationRequested();
            var bloat = await RunBufferbloatAsync(adapter, settings, ct).ConfigureAwait(false);
            var speed = await Probes.Speed(adapter, settings, true, WindowsNetwork.HasGlobalIPv6(adapter), ct).ConfigureAwait(false);
            var dnsIp = adapter.DnsServers.FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork) ?? IPAddress.Parse("1.1.1.1");
            var dnsMs = await Probes.DnsTimedAsync(adapter, dnsIp, 1500, ct).ConfigureAwait(false);

            var watchParts = new List<string>();
            foreach (var wt in settings.CustomWatchlist.Take(3))
            {
                var ms = await Probes.TcpPingAsync(adapter, wt.Host, wt.Port, 1800, ct).ConfigureAwait(false);
                watchParts.Add(ms.HasValue ? $"{wt.Name}: {ms.Value:0}ms" : $"{wt.Name}: Fail");
            }

            rows.Add(new IspBenchmarkRow(
                adapter.Id,
                displayName(adapter),
                bloat?.IdleMs,
                bloat?.LoadedMs,
                bloat?.Grade ?? "—",
                speed,
                dnsMs,
                watchParts.Count > 0 ? string.Join(" · ", watchParts) : "—"));
        }
        return rows.ToArray();
    }

    internal static async Task<HopResult[]> TraceHopsAsync(string hostOrIp, int maxHops = 12, int timeoutMs = 900, CancellationToken ct = default)
    {
        var results = new List<HopResult>(maxHops);
        IPAddress? targetIp = IPAddress.TryParse(hostOrIp.Trim(), out var parsed) ? parsed : null;
        if (targetIp is null)
        {
            try
            {
                var addrs = await Dns.GetHostAddressesAsync(hostOrIp.Trim(), ct).ConfigureAwait(false);
                targetIp = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.FirstOrDefault();
            }
            catch { return []; }
        }
        if (targetIp is null) return [];

        using var ping = new Ping();
        var payload = new byte[32];
        for (var ttl = 1; ttl <= maxHops; ttl++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var opts = new PingOptions(ttl, dontFragment: true);
                var reply = await ping.SendPingAsync(targetIp, timeoutMs, payload, opts).WaitAsync(ct).ConfigureAwait(false);
                var addr = reply.Address?.ToString() ?? "*";
                var role = ttl == 1 ? "Local Router" : reply.Status == IPStatus.Success ? "Destination" :
                    reply.Status == IPStatus.TtlExpired ? "ISP / Transit Hop" : "Timeout";
                double? rtt = reply.Status is IPStatus.Success or IPStatus.TtlExpired ? reply.RoundtripTime : null;
                results.Add(new HopResult(ttl, addr, rtt, role));
                if (reply.Status == IPStatus.Success) break;
            }
            catch
            {
                results.Add(new HopResult(ttl, "*", null, "Timeout"));
            }
        }
        return results.ToArray();
    }

    internal static async Task<OptimizerItem[]> InspectQualityOptimizerAsync(
        Adapter? activeAdapter,
        DnsBenchmarkResult[]? dnsResults,
        CancellationToken ct)
    {
        var items = new List<OptimizerItem>();

        // 1. TCP Auto-Tuning
        var (_, tcpOut) = await Task.Run(() => RunProcess("netsh", "int tcp show global"), ct).ConfigureAwait(false);
        var autoTuningNormal = tcpOut.Contains("Receive Window Auto-Tuning Level", StringComparison.OrdinalIgnoreCase) &&
            tcpOut.Contains("normal", StringComparison.OrdinalIgnoreCase);
        items.Add(new OptimizerItem(
            "tcp_autotuning",
            "Windows TCP Auto-Tuning",
            autoTuningNormal ? "Normal (Optimal)" : "Non-standard / Restricted",
            autoTuningNormal ? "Already optimal for high-throughput connections." : "Set TCP Auto-Tuning to 'normal' to prevent speed throttling.",
            !autoTuningNormal,
            autoTuningNormal ? "Info" : "Warning"));

        // 2. MTU Check
        var mtuState = "1500 bytes (Standard)";
        var mtuRec = "Standard Ethernet MTU looks healthy.";
        var mtuWarn = false;
        if (activeAdapter is not null)
        {
            try
            {
                using var ping = new Ping();
                var opts = new PingOptions(64, dontFragment: true);
                var r1472 = await ping.SendPingAsync("1.1.1.1", 1200, new byte[1472], opts).WaitAsync(ct).ConfigureAwait(false);
                if (r1472.Status == IPStatus.PacketTooBig)
                {
                    mtuState = "< 1500 (Fragmentation detected)";
                    mtuRec = "Your ISP/PPPoE or VPN tunnel uses a smaller MTU (e.g. 1420–1480). Lowering router/TUN MTU prevents stalls.";
                    mtuWarn = true;
                }
            }
            catch { }
        }
        items.Add(new OptimizerItem("mtu", "Path MTU Discovery", mtuState, mtuRec, false, mtuWarn ? "Warning" : "Info"));

        // 3. DNS Optimization opportunity
        if (dnsResults is { Length: > 0 } && dnsResults[0] is { Reachable: true, AvgMs: { } bestMs } best)
        {
            items.Add(new OptimizerItem(
                "dns_best",
                "Recommended Fastest DNS",
                $"Fastest: {best.Preset.Name} ({bestMs:0.#} ms)",
                $"Apply {best.Preset.Name} ({best.Preset.PrimaryV4}) to improve page lookup speed.",
                true,
                "Info"));
        }
        else
        {
            items.Add(new OptimizerItem(
                "dns_best",
                "DNS Speed Check",
                "Not benchmarked yet",
                "Run DNS Benchmark tab to find the fastest DNS for this connection.",
                false,
                "Info"));
        }

        // 4. DNS Cache Flush
        items.Add(new OptimizerItem(
            "flush_dns",
            "Windows DNS Resolver Cache",
            "Active",
            "Flush stale DNS entries after ISP or proxy changes.",
            true,
            "Info"));

        return items.ToArray();
    }

    internal static (bool Ok, string Message) ApplySafeTweaks(
        Adapter? activeAdapter,
        DnsPreset? recommendedDns,
        string journalPath)
    {
        if (!Program.Elevated)
            return (false, "Administrator access is required to apply Windows network optimizations.");

        var originalDns = activeAdapter?.DnsServers.Where(ip => ip.AddressFamily == AddressFamily.InterNetwork)
            .Select(ip => ip.ToString()).ToArray();
        var originalTcp = DetectTcpAutoTuningLevel();
        var journal = new OptimizerJournal(DateTimeOffset.UtcNow, activeAdapter?.Name, originalDns, originalTcp);
        try { JsonFile.Write(journalPath, journal); } catch { }

        var notes = new List<string>();
        var (okTcp, _) = RunProcess("netsh", "int tcp set global autotuninglevel=normal");
        if (okTcp) notes.Add("TCP Auto-Tuning = normal");

        if (activeAdapter is not null && recommendedDns is not null)
        {
            var (okDns, _) = ApplyAdapterDns(activeAdapter, recommendedDns);
            if (okDns) notes.Add($"DNS = {recommendedDns.Name}");
        }

        if (FlushDns()) notes.Add("DNS cache flushed");
        return (true, notes.Count > 0 ? "Applied: " + string.Join(", ", notes) + "." : "No changes required.");
    }

    internal static (bool Ok, string Message) RestoreOptimizerJournal(string journalPath)
    {
        if (!Program.Elevated)
            return (false, "Administrator access is required to restore original Windows network tweaks.");
        var journal = JsonFile.Read<OptimizerJournal>(journalPath);
        if (journal is null)
            return (false, "No saved optimizer backup found.");

        var validLevel = journal.OriginalTcpAutoTuning is "normal" or "disabled" or "restricted" or "highlyrestricted" or "experimental"
            ? journal.OriginalTcpAutoTuning : "normal";
        RunProcess("netsh", $"int tcp set global autotuninglevel={validLevel}");
        if (!string.IsNullOrWhiteSpace(journal.AdapterName))
        {
            var safeName = journal.AdapterName.Replace("\"", "");
            var savedV4 = (journal.OriginalDnsServers ?? [])
                .Where(s => IPAddress.TryParse(s, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork)
                .ToArray();
            if (savedV4.Length > 0)
            {
                RunProcess("netsh", $"interface ip set dns name=\"{safeName}\" static {savedV4[0]} primary validate=no");
                for (var i = 1; i < savedV4.Length; i++)
                    RunProcess("netsh", $"interface ip add dns name=\"{safeName}\" {savedV4[i]} index={i + 1} validate=no");
            }
            else
            {
                RunProcess("netsh", $"interface ip set dns name=\"{safeName}\" source=dhcp");
            }
        }
        FlushDns();
        try { File.Delete(journalPath); } catch { }
        return (true, "Restored original Windows TCP & DNS settings.");
    }

    private static string DetectTcpAutoTuningLevel()
    {
        var (_, tcpOut) = RunProcess("netsh", "int tcp show global");
        foreach (var line in tcpOut.Split('\n'))
        {
            if (!line.Contains("Receive Window Auto-Tuning Level", StringComparison.OrdinalIgnoreCase)) continue;
            var colon = line.IndexOf(':');
            if (colon < 0) continue;
            var val = line[(colon + 1)..].Trim().ToLowerInvariant();
            if (val is "normal" or "disabled" or "restricted" or "highlyrestricted" or "experimental")
                return val;
        }
        return "normal";
    }

    internal static (bool Ok, string Output) RunProcess(string fileName, string arguments, int timeoutMs = 8000)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo(fileName, arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc is null) return (false, $"Failed to start {fileName}.");
            // Read redirected streams asynchronously BEFORE WaitForExit to prevent OS pipe buffer deadlocks.
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(); } catch { }
                return (false, $"{fileName} timed out.");
            }
            Task.WhenAll(outTask, errTask).Wait(1000);
            var stdout = outTask.IsCompletedSuccessfully ? outTask.Result : "";
            var stderr = errTask.IsCompletedSuccessfully ? errTask.Result : "";
            var text = (stdout + " " + stderr).Trim();
            return (proc.ExitCode == 0, text);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
