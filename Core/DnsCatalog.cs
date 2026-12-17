namespace NetSwitch.Core;

public sealed record DnsPreset(
    string Id,
    string Name,
    string Category,
    string PrimaryV4,
    string SecondaryV4,
    string PrimaryV6 = "",
    string SecondaryV6 = "");

public sealed record DnsBenchmarkResult(
    DnsPreset Preset,
    bool Reachable,
    double? AvgMs,
    double? MinMs,
    int SuccessCount,
    int TotalCount);

public static class DnsCatalog
{
    public static IReadOnlyList<DnsPreset> Presets { get; } =
    [
        new("cloudflare", "Cloudflare", "General", "1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001"),
        new("google", "Google Public DNS", "General", "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844"),
        new("quad9", "Quad9 Security", "General", "9.9.9.9", "149.112.112.112", "2620:fe::fe", "2620:fe::9"),
        new("opendns", "OpenDNS", "General", "208.67.222.222", "208.67.220.220"),
        new("adguard", "AdGuard DNS", "Ad-Blocking", "94.140.14.14", "94.140.15.15", "2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff"),
        new("shecan", "Shecan", "Gaming / Bypass", "178.22.122.100", "185.51.200.2"),
        new("electro", "Electro", "Gaming / Bypass", "78.157.42.100", "78.157.42.101"),
        new("radar", "Radar Game", "Gaming / Bypass", "10.202.10.10", "10.202.10.11"),
        new("begzar", "Begzar", "Gaming / Bypass", "185.55.226.26", "185.55.225.25")
    ];

    public static DnsPreset? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : Presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public static DnsBenchmarkResult[] Rank(IEnumerable<DnsBenchmarkResult> results) =>
        results
            .OrderByDescending(r => r.Reachable)
            .ThenByDescending(r => r.SuccessCount)
            .ThenBy(r => r.AvgMs ?? double.MaxValue)
            .ToArray();
}
