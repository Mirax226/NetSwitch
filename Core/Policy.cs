using System.ComponentModel;

namespace NetSwitch.Core;

public enum Mode { SmartAuto, Priority, Manual }

public sealed record Settings
{
    [Browsable(false)] public Mode Mode { get; set; }
    [Browsable(false)]
    public string? ManualAdapterId { get; set; }

    [Category("Monitoring")]
    [DisplayName("Check Interval (seconds)")]
    [Description("How often NetSwitch probes each physical connection (2–300 seconds).")]
    public int IntervalSeconds { get; set; } = 5;

    [Category("Monitoring")]
    [DisplayName("Probe Timeout (ms)")]
    [Description("Maximum wait time per HTTPS/DNS probe (200–10000 ms, must be less than Check Interval).")]
    public int TimeoutMs { get; set; } = 3500;

    [Category("Monitoring")]
    [DisplayName("Minimum Samples")]
    [Description("Minimum number of valid probe samples before automatic switching considers a connection (1–30).")]
    public int MinimumSamples { get; set; } = 3;

    [Category("Failover Thresholds")]
    [DisplayName("Offline Cycles")]
    [Description("Consecutive failed cycles before declaring a connection offline and triggering emergency failover (1–30).")]
    public int OfflineCycles { get; set; } = 2;

    [Category("Failover Thresholds")]
    [DisplayName("Poor Quality Cycles")]
    [Description("Consecutive degraded cycles before switching away from a poor connection (1–30).")]
    public int PoorCycles { get; set; } = 3;

    [Category("Failover Thresholds")]
    [DisplayName("Recovery Cycles")]
    [Description("Consecutive healthy cycles required before a standby or recovered connection becomes eligible (1–30).")]
    public int RecoveryCycles { get; set; } = 4;

    [Category("Failover Thresholds")]
    [DisplayName("Poor Latency Threshold (ms)")]
    [Description("Average round-trip latency at or above which a cycle is marked degraded (20–4000 ms).")]
    public int PoorLatencyMs { get; set; } = 400;

    [Category("Failover Thresholds")]
    [DisplayName("Poor Probe Loss Threshold (%)")]
    [Description("Instantaneous probe loss percentage at or above which a cycle is marked degraded (1–100%).")]
    public int PoorLossPercent { get; set; } = 20;

    [Category("Failover Thresholds")]
    [DisplayName("Minimum Speed (Mb/s)")]
    [Description("Measured throughput below which a connection is marked degraded (0–1000 Mb/s).")]
    public double MinimumMbps { get; set; } = 0.5;

    [Category("Failover Thresholds")]
    [DisplayName("Smart Score Margin")]
    [Description("Minimum quality score lead required in Smart Auto mode to switch electively (1–100 points).")]
    public int ScoreMargin { get; set; } = 15;

    [Category("Failover Thresholds")]
    [DisplayName("Switch Cooldown (seconds)")]
    [Description("Minimum wait between non-emergency switches to prevent flapping (0–3600 seconds).")]
    public int CooldownSeconds { get; set; } = 30;

    [Category("Speed Test")]
    [DisplayName("Enable Speed Test")]
    [Description("Periodically measure lightweight download throughput on eligible connections.")]
    public bool SpeedEnabled { get; set; } = true;

    [Category("Speed Test")]
    [DisplayName("Speed Test Interval (seconds)")]
    [Description("How often to run a staggered speed check per adapter (30–3600 seconds).")]
    public int SpeedIntervalSeconds { get; set; } = 60;

    [Category("Speed Test")]
    [DisplayName("Speed Test Payload (bytes)")]
    [Description("Download sample size per speed check (8192–1048576 bytes).")]
    public int SpeedBytes { get; set; } = 262144;

    [Category("Compatibility")]
    [DisplayName("FlClash / Proxy TUN Compatibility")]
    [Description("Manage physical InterfaceMetric priority when a Proxy/TUN overlay (e.g., FlClash, Mihomo) is active without an unmanaged default route.")]
    public bool FlClashCompatibility { get; set; } = true;

    [Category("Monitoring")]
    [DisplayName("Desktop Switch Notifications")]
    [Description("Show a Windows notification when NetSwitch automatically switches connections.")]
    public bool NotifyOnSwitch { get; set; } = true;

    [Browsable(false)] public string Theme { get; set; } = "Follow System";
    [Browsable(false)] public string Language { get; set; } = "English";
    [Browsable(false)] public string TrayIconStyle { get; set; } = "BrandBadge";
    [Browsable(false)] public bool ElevatedStartupTask { get; set; } = false;
    [Browsable(false)] public bool GatewayCheckEnabled { get; set; } = true;
    [Browsable(false)] public bool CaptivePortalCheckEnabled { get; set; } = true;
    [Browsable(false)] public bool ProxyHealthCheckEnabled { get; set; } = true;
    [Browsable(false)] public bool AutoDnsFailoverEnabled { get; set; } = true;
    [Browsable(false)] public bool PersistentTrafficEnabled { get; set; } = true;
    [Browsable(false)] public bool UptimeHistoryEnabled { get; set; } = true;
    [Browsable(false)] public bool GlobalHotkeyEnabled { get; set; } = true;
    [Browsable(false)] public string GlobalHotkey { get; set; } = "Ctrl+Alt+N";
    [Browsable(false)] public bool SwitchUndoToastEnabled { get; set; } = true;
    [Browsable(false)] public int SwitchUndoSeconds { get; set; } = 10;
    [Browsable(false)] public bool SwitchHooksEnabled { get; set; } = true;
    [Browsable(false)] public string SwitchHookCommand { get; set; } = "";
    [Browsable(false)] public bool LocationProfilesEnabled { get; set; } = true;
    [Browsable(false)] public List<LocationProfile> LocationProfiles { get; set; } = [];
    [Browsable(false)] public bool SchedulesEnabled { get; set; } = true;
    [Browsable(false)] public List<ScheduleRule> Schedules { get; set; } = [];
    [Browsable(false)] public bool AutoCheckUpdatesEnabled { get; set; } = true;
    [Browsable(false)] public bool AutoInstallUpdatesEnabled { get; set; } = true;
    [Browsable(false)] public string UpdateSourceUrl { get; set; } = UpdateSourceParser.DefaultUpdateSourceUrl;
    [Browsable(false)] public bool AppUsageTrackingEnabled { get; set; } = true;
    [Browsable(false)] public bool BackgroundSpikeAlertEnabled { get; set; } = true;
    [Browsable(false)] public double SpikeAlertMbPerSec { get; set; } = 5.0;
    [Browsable(false)] public bool MiniWidgetEdgeSnap { get; set; } = true;
    [Browsable(false)] public bool MiniWidgetHideFullscreen { get; set; } = true;
    [Browsable(false)] public bool SoundAlertsEnabled { get; set; } = true;
    [Browsable(false)] public string DisconnectSound { get; set; } = "SoftChime";
    [Browsable(false)] public string DisconnectSoundPath { get; set; } = "";
    [Browsable(false)] public int SoundVolumePercent { get; set; } = 70;
    [Browsable(false)] public string PopupPosition { get; set; } = "BottomRight";
    [Browsable(false)] public string PopupSize { get; set; } = "Medium";
    [Browsable(false)] public int PopupScalePercent { get; set; } = 100;
    [Browsable(false)] public int? PopupCustomX { get; set; } = null;
    [Browsable(false)] public int? PopupCustomY { get; set; } = null;
    [Browsable(false)] public bool QuietMode { get; set; } = false;
    [Browsable(false)] public bool MultiWanDownloaderEnabled { get; set; } = true;
    [Browsable(false)] public bool DownloadSuggestionEnabled { get; set; } = true;
    [Browsable(false)] public string DownloadFolder { get; set; } = "";
    [Browsable(false)] public int DownloadStreamsPerAdapter { get; set; } = 4;
    [Browsable(false)] public int MaxConcurrentDownloads { get; set; } = 3;
    [Browsable(false)] public double DownloadSpeedLimitMbPerSec { get; set; } = 0;
    [Browsable(false)] public bool DownloadSlowMode { get; set; } = false;
    [Browsable(false)] public string DownloadExcludedDomains { get; set; } = "";
    [Browsable(false)] public List<WatchTarget> CustomWatchlist { get; set; } =
    [
        new("Cloudflare", "1.1.1.1", 443),
        new("Google DNS", "8.8.8.8", 443)
    ];

    [Browsable(false)] public List<string> Priority { get; set; } = [];
    [Browsable(false)] public Dictionary<string, AdapterSettings> Adapters { get; set; } = [];
    [Browsable(false)]
    public List<ProbeTarget> Targets { get; set; } =
    [
        new("https://www.cloudflare.com/cdn-cgi/trace", "104.16.124.96", "2606:4700::6810:7c60", "1.1.1.1", "2606:4700:4700::1111"),
        new("https://www.gstatic.com/generate_204", "142.251.150.120", "2a00:1450:4001:82f::2003", "8.8.8.8", "2001:4860:4860::8888"),
        new("https://github.com/robots.txt", "140.82.114.4", "", "", "")
    ];
    [Browsable(false)] public string SpeedUrl { get; set; } = "https://speed.cloudflare.com/__down?bytes={bytes}";
    [Browsable(false)] public string SpeedIPv4 { get; set; } = "162.159.140.220";
    [Browsable(false)] public string SpeedIPv6 { get; set; } = "2606:4700:7::a29f:8cdc";

    public Settings DeepCopy() => this with
    {
        Priority = [.. Priority],
        Adapters = Adapters.ToDictionary(pair => pair.Key, pair => pair.Value with { }),
        Targets = Targets.Select(target => target with { }).ToList(),
        LocationProfiles = (LocationProfiles ?? []).Select(p => p with { }).ToList(),
        Schedules = (Schedules ?? []).Select(s => s with { DaysOfWeek = [.. (s.DaysOfWeek ?? [])] }).ToList(),
        CustomWatchlist = (CustomWatchlist ?? []).Select(w => w with { }).ToList()
    };
}

public sealed record AdapterSettings(
    string Alias = "",
    bool Excluded = false,
    bool DisableSpeed = false,
    double? DataCapMb = null,
    string? PreferredDnsId = null,
    string DataCapPeriod = "Session");
public sealed record WatchTarget(string Name, string Host, int Port = 443);
public sealed record LocationProfile(string Name, string MatchSsidOrGateway, string PresetName, double? DataCapMb = null, bool Enabled = true);
public sealed record ProbeTarget(string Url, string IPv4, string IPv6, string DnsIPv4, string DnsIPv6);
public sealed record NetworkState(string Id, int? Score, int Healthy, int Failures, int Poor, int Samples, bool Known = true);
public sealed record SwitchDecision(string? TargetId, string Reason);

public static class SettingsPresets
{
    public static Settings Balanced(Settings current) => current.DeepCopy() with
    {
        IntervalSeconds = 5, TimeoutMs = 3500, OfflineCycles = 2, PoorCycles = 3, RecoveryCycles = 4,
        MinimumSamples = 3, PoorLatencyMs = 400, PoorLossPercent = 20, MinimumMbps = 0.5,
        ScoreMargin = 15, CooldownSeconds = 30, SpeedEnabled = true, SpeedIntervalSeconds = 60, SpeedBytes = 262144
    };

    public static Settings FastFailover(Settings current) => current.DeepCopy() with
    {
        IntervalSeconds = 3, TimeoutMs = 2400, OfflineCycles = 2, PoorCycles = 2, RecoveryCycles = 3,
        MinimumSamples = 2, PoorLatencyMs = 350, PoorLossPercent = 20, MinimumMbps = 0.5,
        ScoreMargin = 12, CooldownSeconds = 15, SpeedEnabled = true, SpeedIntervalSeconds = 60, SpeedBytes = 131072
    };

    public static Settings UltraStable(Settings current) => current.DeepCopy() with
    {
        IntervalSeconds = 6, TimeoutMs = 4500, OfflineCycles = 3, PoorCycles = 4, RecoveryCycles = 5,
        MinimumSamples = 4, PoorLatencyMs = 500, PoorLossPercent = 30, MinimumMbps = 0.3,
        ScoreMargin = 20, CooldownSeconds = 60, SpeedEnabled = true, SpeedIntervalSeconds = 90, SpeedBytes = 262144
    };

    public static Settings LowData(Settings current) => current.DeepCopy() with
    {
        IntervalSeconds = 10, TimeoutMs = 3500, OfflineCycles = 2, PoorCycles = 3, RecoveryCycles = 4,
        MinimumSamples = 3, PoorLatencyMs = 450, PoorLossPercent = 25, MinimumMbps = 0.2,
        ScoreMargin = 15, CooldownSeconds = 45, SpeedEnabled = false, SpeedIntervalSeconds = 120, SpeedBytes = 65536
    };
}

public sealed class SwitchPolicy
{
    public string? Choose(Settings settings, IReadOnlyList<NetworkState> networks, string? active,
        DateTimeOffset now, DateTimeOffset? lastSwitch) =>
        ChooseWithReason(settings, networks, active, now, lastSwitch).TargetId;

    public string? ChooseNextBest(IReadOnlyList<NetworkState> networks, string? active) =>
        networks.Where(network => network.Id != active && network.Known && network.Failures == 0 && network.Score.HasValue)
            .OrderByDescending(network => network.Score)
            .ThenByDescending(network => network.Healthy)
            .FirstOrDefault()?.Id;

    public SwitchDecision ChooseWithReason(Settings settings, IReadOnlyList<NetworkState> networks, string? active,
        DateTimeOffset now, DateTimeOffset? lastSwitch)
    {
        if (settings.Mode == Mode.Manual) return new(null, "");
        var current = networks.FirstOrDefault(network => network.Id == active);
        var emergency = active is not null && (current is null || current.Failures >= settings.OfflineCycles);
        if (!emergency && lastSwitch is { } switched && (now - switched).TotalSeconds < settings.CooldownSeconds)
            return new(null, "");
        var eligible = networks.Where(network => network.Id != active && network.Known &&
            network.Failures == 0 && network.Poor == 0 && network.Score.HasValue &&
            network.Samples >= settings.MinimumSamples && network.Healthy >= settings.RecoveryCycles);
        var candidate = settings.Mode == Mode.Priority ? eligible.FirstOrDefault() :
            eligible.OrderByDescending(network => network.Score).FirstOrDefault();
        if (candidate is null) return new(null, "");
        if (emergency) return new(candidate.Id, current is null ? "Adapter disconnected failover" : "Offline failover");
        if (active is null) return new(candidate.Id, "Initial selection");
        if (current is null || !current.Known || current.Samples < settings.MinimumSamples || current.Failures != 0)
            return new(null, "");
        if (current.Poor >= settings.PoorCycles) return new(candidate.Id, "Poor quality failover");
        if (settings.Mode == Mode.Priority)
            return networks.TakeWhile(network => network.Id != active).Any(network => network.Id == candidate.Id)
                ? new(candidate.Id, "Priority recovery") : new(null, "");
        if (current.Score is { } score && candidate.Score is { } candidateScore && candidateScore >= score + settings.ScoreMargin)
            return new(candidate.Id, $"Higher score (+{candidateScore - score})");
        return new(null, "");
    }
}
