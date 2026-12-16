using System.ComponentModel;

namespace NetSwitch.Core;

public enum Mode { SmartAuto, Priority, Manual }

public sealed record Settings
{
    [Browsable(false)] public Mode Mode { get; set; }
    [Browsable(false)]
    public string? ManualAdapterId { get; set; }
    public int IntervalSeconds { get; set; } = 5;
    public int OfflineCycles { get; set; } = 2;
    public int PoorCycles { get; set; } = 3;
    public int RecoveryCycles { get; set; } = 4;
    public int MinimumSamples { get; set; } = 3;
    public int PoorLatencyMs { get; set; } = 400;
    public int PoorLossPercent { get; set; } = 20;
    public double MinimumMbps { get; set; } = 0.5;
    public int ScoreMargin { get; set; } = 15;
    public int CooldownSeconds { get; set; } = 30;
    public int TimeoutMs { get; set; } = 2200;
    public int SpeedIntervalSeconds { get; set; } = 60;
    public int SpeedBytes { get; set; } = 262144;
    public bool SpeedEnabled { get; set; } = true;
    public bool FlClashCompatibility { get; set; } = true;
    [Browsable(false)] public string Theme { get; set; } = "Follow System";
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
}
public sealed record AdapterSettings(string Alias = "", bool Excluded = false, bool DisableSpeed = false);
public sealed record ProbeTarget(string Url, string IPv4, string IPv6, string DnsIPv4, string DnsIPv6);
public sealed record NetworkState(string Id, int? Score, int Healthy, int Failures, int Poor, int Samples, bool Known = true);

public sealed class SwitchPolicy
{
    public string? Choose(Settings settings, IReadOnlyList<NetworkState> networks, string? active,
        DateTimeOffset now, DateTimeOffset? lastSwitch)
    {
        if (settings.Mode == Mode.Manual) return null;
        var current = networks.FirstOrDefault(network => network.Id == active);
        var emergency = active is not null && (current is null || current.Failures >= settings.OfflineCycles);
        if (!emergency && lastSwitch is { } switched && (now - switched).TotalSeconds < settings.CooldownSeconds)
            return null;
        var eligible = networks.Where(network => network.Id != active && network.Known &&
            network.Failures == 0 && network.Poor == 0 && network.Score.HasValue &&
            network.Samples >= settings.MinimumSamples && network.Healthy >= settings.RecoveryCycles);
        var candidate = settings.Mode == Mode.Priority ? eligible.FirstOrDefault() :
            eligible.OrderByDescending(network => network.Score).FirstOrDefault();
        if (candidate is null) return null;
        if (emergency || active is null) return candidate.Id;
        if (current is null || !current.Known || current.Samples < settings.MinimumSamples || current.Failures != 0)
            return null;
        if (current.Poor >= settings.PoorCycles) return candidate.Id;
        if (settings.Mode == Mode.Priority)
            return networks.TakeWhile(network => network.Id != active).Any(network => network.Id == candidate.Id)
                ? candidate.Id : null;
        return current.Score is { } score && candidate.Score >= score + settings.ScoreMargin ? candidate.Id : null;
    }
}
