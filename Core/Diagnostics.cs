namespace NetSwitch.Core;

public enum DiagnosticSeverity { Info, Warning, Critical }

public sealed record DiagnosticFinding(
    DiagnosticSeverity Severity,
    string Title,
    string Detail,
    string Recommendation);

public sealed record ProbeEndpointSnapshot(
    string Url,
    string Address,
    int Family,
    bool Tcp,
    bool Https,
    double RttMs,
    string Detail);

public sealed record AdapterDiagnosticInput(
    string Id,
    string DisplayName,
    string InterfaceName,
    string Kind,
    bool Up,
    bool Eligible,
    bool Excluded,
    bool HasGlobalIPv6,
    bool HasIPv6DefaultRoute,
    string[] GatewaysIPv4,
    Quality? Quality,
    ProbeEndpointSnapshot[] Probes);

public sealed record SwitchRecord(DateTimeOffset At, string Connection, string Outcome);

public sealed record DiagnosticsInput(
    Settings Settings,
    IReadOnlyList<AdapterDiagnosticInput> Adapters,
    string? ActiveId,
    bool Overlay,
    bool OverlayManaged,
    string RouteStatus,
    bool RecoveryPending,
    IReadOnlyList<SwitchRecord> RecentEvents,
    DateTimeOffset Now);

public static class DiagnosticsAnalyzer
{
    public static IReadOnlyList<DiagnosticFinding> Analyze(DiagnosticsInput input)
    {
        var findings = new List<DiagnosticFinding>();

        if (input.RecoveryPending)
        {
            findings.Add(new(
                DiagnosticSeverity.Critical,
                "Pending route recovery journal",
                "NetSwitch has saved routing changes on disk that have not been restored yet.",
                "Use Restore Windows Defaults (with Administrator access) to cleanly revert metrics if switching is not active."));
        }

        var managed = input.Adapters.Where(adapter => adapter.Eligible && !adapter.Excluded).ToArray();
        var testedManaged = managed.Where(adapter => adapter.Quality is not null).ToArray();
        if (testedManaged.Length > 0 && testedManaged.All(adapter =>
                adapter.Quality!.Status == Health.Offline || adapter.Quality.Https == false))
        {
            findings.Add(new(
                DiagnosticSeverity.Critical,
                "All eligible connections are unreachable",
                "None of the active, non-excluded physical adapters could complete a direct HTTPS check.",
                "Verify upstream internet connectivity, firewall rules, or review Test Destinations in Settings."));
        }

        if (input.Overlay && !input.OverlayManaged)
        {
            var recommendation = !input.Settings.FlClashCompatibility
                ? "Enable 'FlClash / Proxy TUN Compatibility' in Settings if you use a split-route TUN proxy."
                : "Disconnect or deprioritize the unmanaged VPN default route (0.0.0.0/0) before enabling automatic switching.";
            findings.Add(new(
                DiagnosticSeverity.Warning,
                "Unmanaged VPN or overlay blocking switches",
                input.RouteStatus,
                recommendation));
        }
        else if (input.Overlay && input.OverlayManaged)
        {
            findings.Add(new(
                DiagnosticSeverity.Info,
                "Proxy/TUN overlay managed cleanly",
                "A proxy or TUN overlay is active; NetSwitch is managing physical InterfaceMetric priority for egress selection.",
                "No action needed. Physical egress switches automatically while preserving your proxy configuration."));
        }

        var windowStart = input.Now.AddMinutes(-10);
        var recentSwitches = input.RecentEvents.Count(item =>
            item.At >= windowStart && item.Outcome.StartsWith("Switched", StringComparison.OrdinalIgnoreCase));
        if (recentSwitches >= 4)
        {
            findings.Add(new(
                DiagnosticSeverity.Warning,
                $"Rapid switching detected ({recentSwitches} switches in 10 min)",
                "Frequent failovers can disrupt active connections and usually indicate tight probe timeouts or an unstable primary link.",
                "Increase Probe Timeout (e.g., 3500–4500 ms), Offline Cycles (3), or Switch Cooldown (45–60 s) in Settings."));
        }

        var tcpOkHttpsTimedOut = input.Adapters
            .SelectMany(adapter => adapter.Probes)
            .Where(probe => probe.Tcp && !probe.Https &&
                probe.Detail.Contains("Timed out", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (tcpOkHttpsTimedOut.Length > 0 && input.Settings.TimeoutMs < 3000)
        {
            findings.Add(new(
                DiagnosticSeverity.Warning,
                "Probe timeout too tight for TLS handshakes",
                $"{tcpOkHttpsTimedOut.Length} probe(s) connected over TCP but timed out during TLS/HTTPS within {input.Settings.TimeoutMs} ms.",
                "Raise Probe Timeout in Settings to 3500–4000 ms to prevent false offline failovers under load."));
        }

        var sharedGateways = managed
            .SelectMany(adapter => adapter.GatewaysIPv4.Distinct(StringComparer.Ordinal)
                .Select(gateway => (Gateway: gateway, Adapter: adapter)))
            .GroupBy(item => item.Gateway, StringComparer.Ordinal)
            .Where(group => group.Count() >= 2)
            .ToArray();
        foreach (var group in sharedGateways)
        {
            var names = string.Join(", ", group.Select(item => item.Adapter.DisplayName));
            findings.Add(new(
                DiagnosticSeverity.Warning,
                $"Shared IPv4 gateway ({group.Key})",
                $"{names} share the same default gateway ({group.Key}) and likely depend on the same upstream router/ISP.",
                "If that router or ISP goes down, both adapters will fail together. Consider excluding one or using distinct uplinks."));
        }

        var linkLocalIpv6Only = managed
            .Where(adapter => adapter.HasIPv6DefaultRoute && !adapter.HasGlobalIPv6)
            .ToArray();
        if (linkLocalIpv6Only.Length > 0)
        {
            var names = string.Join(", ", linkLocalIpv6Only.Select(adapter => adapter.DisplayName));
            findings.Add(new(
                DiagnosticSeverity.Info,
                "Link-local-only IPv6 route detected",
                $"{names} advertise an IPv6 default route without a global unicast IPv6 address.",
                "NetSwitch automatically skips non-routable IPv6 probes on these adapters and monitors IPv4 cleanly."));
        }

        var dnsBlockedButHttpsOk = managed
            .Where(adapter => adapter.Quality is { Https: true, Dns: false })
            .ToArray();
        if (dnsBlockedButHttpsOk.Length > 0)
        {
            findings.Add(new(
                DiagnosticSeverity.Info,
                "Direct UDP DNS unresponsive (HTTPS healthy)",
                $"{dnsBlockedButHttpsOk.Length} adapter(s) pass authenticated HTTPS checks while direct UDP port 53 queries do not reply.",
                "This is normal on networks with DNS filtering or proxy DNS. Failover health uses direct HTTPS and is unaffected."));
        }

        var healthyManaged = managed.Count(adapter => adapter.Quality is { Https: true });
        if (managed.Length < 2)
        {
            findings.Add(new(
                DiagnosticSeverity.Info,
                "No backup physical connection available",
                managed.Length == 0
                    ? "No eligible physical adapters are currently active."
                    : "Only one eligible physical adapter is connected; automatic failover requires at least two.",
                "Connect a secondary network (e.g., Wi-Fi, Ethernet, or USB tethering) to enable automatic failover."));
        }
        else if (healthyManaged < 2 && testedManaged.Length >= 2)
        {
            findings.Add(new(
                DiagnosticSeverity.Info,
                "Standby backup connection is not healthy",
                $"Only {healthyManaged} of {managed.Length} eligible adapters currently pass HTTPS checks.",
                "Inspect the unhealthy adapter's probe details below to confirm whether its uplink is offline or throttled."));
        }

        if (findings.Count == 0)
        {
            findings.Add(new(
                DiagnosticSeverity.Info,
                "All network checks look healthy",
                "Multiple physical connections are healthy and ready for automatic failover.",
                "No configuration changes needed."));
        }

        return findings;
    }

    public static Settings? SuggestTuning(DiagnosticsInput input, out string summary)
    {
        var updated = input.Settings.DeepCopy();
        var changes = new List<string>();

        var tcpOkHttpsTimedOut = input.Adapters
            .SelectMany(adapter => adapter.Probes)
            .Any(probe => probe.Tcp && !probe.Https &&
                probe.Detail.Contains("Timed out", StringComparison.OrdinalIgnoreCase));
        if (tcpOkHttpsTimedOut && updated.TimeoutMs < 3500)
        {
            updated.TimeoutMs = Math.Min(3800, Math.Max(3500, updated.IntervalSeconds * 1000 - 500));
            if (updated.TimeoutMs >= updated.IntervalSeconds * 1000)
            {
                updated.IntervalSeconds = Math.Max(updated.IntervalSeconds, 5);
                updated.TimeoutMs = 3500;
            }
            changes.Add($"Probe Timeout → {updated.TimeoutMs} ms");
        }

        var windowStart = input.Now.AddMinutes(-10);
        var recentSwitches = input.RecentEvents.Count(item =>
            item.At >= windowStart && item.Outcome.StartsWith("Switched", StringComparison.OrdinalIgnoreCase));
        if (recentSwitches >= 4)
        {
            if (updated.TimeoutMs < 4000)
            {
                updated.IntervalSeconds = Math.Max(updated.IntervalSeconds, 6);
                updated.TimeoutMs = 4000;
                changes.Add($"Interval → {updated.IntervalSeconds}s, Timeout → {updated.TimeoutMs} ms");
            }
            if (updated.OfflineCycles < 3)
            {
                updated.OfflineCycles = 3;
                changes.Add("Offline Cycles → 3");
            }
            if (updated.CooldownSeconds < 45)
            {
                updated.CooldownSeconds = 45;
                changes.Add("Switch Cooldown → 45s");
            }
        }

        if (input.Overlay && !input.OverlayManaged && !updated.FlClashCompatibility)
        {
            updated.FlClashCompatibility = true;
            changes.Add("FlClash / Proxy TUN Compatibility → Enabled");
        }

        if (changes.Count == 0)
        {
            summary = "";
            return null;
        }

        summary = string.Join("; ", changes);
        return updated;
    }
}
