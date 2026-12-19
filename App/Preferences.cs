using System.Net;
using System.Net.Sockets;
using Microsoft.Win32;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed record UiStateData(int Width, int Height, bool Maximized, bool ShowMiniWidget = false, int? WidgetX = null, int? WidgetY = null);

internal static class Preferences
{
    internal static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetSwitch");
    internal static string Config => Path.Combine(Folder, "settings.json");
    internal static string Journal => Path.Combine(Folder, "routing-recovery.json");
    internal static string History => Path.Combine(Folder, "history.json");
    internal static string UiState => Path.Combine(Folder, "ui-state.json");
    internal static string UsageHistory => Path.Combine(Folder, "usage-history.json");
    internal static string AppUsage => Path.Combine(Folder, "app-usage.json");
    internal static string UptimeHistory => Path.Combine(Folder, "uptime-history.json");
    internal static string OptimizerJournal => Path.Combine(Folder, "optimizer-journal.json");
    internal static string DownloadsState => Path.Combine(Folder, "downloads.json");
    internal static string DefaultDownloadFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    internal static Settings ExportPortable(Settings source) => Validate(source.DeepCopy()) with
    {
        ManualAdapterId = null,
        Priority = [],
        Adapters = [],
        Schedules = []
    };

    internal static Settings MergeImported(Settings current, Settings imported)
    {
        var valid = Validate(imported.DeepCopy());
        return valid with
        {
            Mode = current.Mode,
            ManualAdapterId = current.ManualAdapterId,
            Priority = [.. current.Priority],
            Adapters = current.Adapters.ToDictionary(pair => pair.Key, pair => pair.Value with { }),
            Schedules = (current.Schedules ?? []).Select(s => s with { DaysOfWeek = [.. (s.DaysOfWeek ?? [])] }).ToList()
        };
    }

    internal static Settings Validate(Settings settings)
    {
        if (!Enum.IsDefined(settings.Mode) || settings.IntervalSeconds is < 2 or > 300 ||
            settings.TimeoutMs is < 200 or > 10000 || settings.TimeoutMs >= settings.IntervalSeconds * 1000 ||
            settings.OfflineCycles is < 1 or > 30 || settings.PoorCycles is < 1 or > 30 ||
            settings.RecoveryCycles is < 1 or > 30 || settings.MinimumSamples is < 1 or > 30 ||
            settings.PoorLatencyMs is < 20 or > 4000 || settings.PoorLossPercent is < 1 or > 100 ||
            !double.IsFinite(settings.MinimumMbps) || settings.MinimumMbps is < 0 or > 1000 ||
            settings.ScoreMargin is < 1 or > 100 || settings.CooldownSeconds is < 0 or > 3600 ||
            settings.SpeedIntervalSeconds is < 30 or > 3600 || settings.SpeedBytes is < 8192 or > 1048576 ||
            settings.Theme is not ("Follow System" or "Dark" or "Light") ||
            settings.Language is not ("English" or "فارسی") ||
            settings.TrayIconStyle is not ("BrandBadge" or "StatusColor") ||
            settings.DisconnectSound is not ("SoftChime" or "DoubleBeep" or "AlertPulse" or "RadarPing" or "UrgentTone" or "Custom" or "None") ||
            settings.DisconnectSoundPath is null ||
            settings.SoundVolumePercent is < 0 or > 100 ||
            settings.PopupPosition is not ("BottomRight" or "BottomLeft" or "TopRight" or "TopLeft" or "TopCenter" or "BottomCenter" or "Custom") ||
            settings.PopupSize is not ("Compact" or "Medium" or "Large") ||
            settings.PopupScalePercent is < 80 or > 150 ||
            settings.SwitchUndoSeconds is < 3 or > 60 ||
            settings.DownloadStreamsPerAdapter is < 1 or > 16 ||
            settings.MaxConcurrentDownloads is < 1 or > 8 ||
            !double.IsFinite(settings.DownloadSpeedLimitMbPerSec) || settings.DownloadSpeedLimitMbPerSec is < 0 or > 500 ||
            !double.IsFinite(settings.SpikeAlertMbPerSec) || settings.SpikeAlertMbPerSec is < 0.5 or > 500 ||
            settings.Priority is null || settings.LocationProfiles is null || settings.CustomWatchlist is null ||
            settings.Schedules is null || settings.UpdateSourceUrl is null ||
            settings.Schedules.Any(r => r is null || string.IsNullOrWhiteSpace(r.AdapterId) ||
                !ScheduleEvaluator.TryParseTime(r.StartTime, out _) ||
                (!string.IsNullOrWhiteSpace(r.EndTime) && !ScheduleEvaluator.TryParseTime(r.EndTime, out _)) ||
                (r.DaysOfWeek is not null && r.DaysOfWeek.Any(d => d is < 0 or > 6))) ||
            settings.Adapters is null || settings.Adapters.Any(pair => pair.Value is null || pair.Value.Alias is null))
            throw new InvalidDataException("A monitoring setting is outside its supported range.");

        if (settings.Targets is null || settings.Targets.Count is < 2 or > 6 ||
            settings.Targets.Any(target => target is null || !Https(target.Url) ||
                !InternetLiteral(target.IPv4, AddressFamily.InterNetwork) ||
                !InternetLiteral(target.IPv6, AddressFamily.InterNetworkV6) ||
                !Literal(target.DnsIPv4, AddressFamily.InterNetwork) || !Literal(target.DnsIPv6, AddressFamily.InterNetworkV6) ||
                (target.IPv4.Length == 0 && target.IPv6.Length == 0)) ||
            settings.Targets.Select(target => new Uri(target.Url).IdnHost).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2)
            throw new InvalidDataException("Enter two to six HTTPS targets on at least two hosts, with matching public IP literals.");

        if (settings.SpeedUrl is null || !Https(settings.SpeedUrl.Replace("{bytes}", "8192")) ||
            !Literal(settings.SpeedIPv4, AddressFamily.InterNetwork) || !Literal(settings.SpeedIPv6, AddressFamily.InterNetworkV6))
            throw new InvalidDataException("The speed URL and IP literals are invalid.");
        return settings;
    }

    private static bool Https(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.UserInfo.Length == 0;

    private static bool Literal(string? value, AddressFamily family) => value is not null &&
        (value.Length == 0 || (IPAddress.TryParse(value, out var address) && address.AddressFamily == family));

    private static bool InternetLiteral(string? value, AddressFamily family)
    {
        if (value == "") return true;
        if (!IPAddress.TryParse(value, out var address) || address.AddressFamily != family) return false;
        var bytes = address.GetAddressBytes();
        if (family == AddressFamily.InterNetworkV6)
            return address.ScopeId == 0 && (bytes[0] & 0xe0) == 0x20 &&
                !bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0x20, 0x01, 0x0d, 0xb8 });

        return bytes[0] is not (0 or 10 or 127 or >= 224) && (bytes[0], bytes[1], bytes[2]) is not
            ((100, >= 64 and <= 127, _) or (169, 254, _) or (172, >= 16 and <= 31, _) or
             (192, 168, _) or (192, 0, 2) or (198, 18 or 19, _) or (198, 51, 100) or (203, 0, 113));
    }

    internal static bool Startup
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            return key?.GetValue("NetSwitch") is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (value) key.SetValue("NetSwitch", $"\"{Application.ExecutablePath}\" --tray");
            else key.DeleteValue("NetSwitch", throwOnMissingValue: false);
        }
    }

    internal static void RefreshStartupPathIfEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (key?.GetValue("NetSwitch") is not string existing) return;
            var expected = $"\"{Application.ExecutablePath}\" --tray";
            if (!string.Equals(existing.Trim(), expected, StringComparison.OrdinalIgnoreCase))
                Startup = true;
        }
        catch { }
    }

    internal static bool DarkSystem
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
    }
}
