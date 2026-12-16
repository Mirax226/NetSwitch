using System.Net;
using System.Net.Sockets;
using Microsoft.Win32;
using NetSwitch.Core;

namespace NetSwitch;

internal static class Preferences
{
    internal static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetSwitch");
    internal static string Config => Path.Combine(Folder, "settings.json");
    internal static string Journal => Path.Combine(Folder, "routing-recovery.json");
    internal static string History => Path.Combine(Folder, "history.json");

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
            settings.Theme is not ("Follow System" or "Dark" or "Light") || settings.Priority is null ||
            settings.Adapters is null || settings.Adapters.Any(pair => pair.Value is null || pair.Value.Alias is null))
            throw new InvalidDataException("A monitoring setting is outside its supported range.");

        if (settings.Targets is null || settings.Targets.Count is < 2 or > 6 ||
            settings.Targets.Any(target => target is null || !Https(target.Url) ||
                !Literal(target.IPv4, AddressFamily.InterNetwork) || !Literal(target.IPv6, AddressFamily.InterNetworkV6) ||
                !Literal(target.DnsIPv4, AddressFamily.InterNetwork) || !Literal(target.DnsIPv6, AddressFamily.InterNetworkV6) ||
                (target.IPv4.Length == 0 && target.IPv6.Length == 0)) ||
            settings.Targets.Select(target => new Uri(target.Url).IdnHost).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2)
            throw new InvalidDataException("Enter two to six HTTPS targets on at least two hosts, with matching IP literals.");

        if (settings.SpeedUrl is null || !Https(settings.SpeedUrl.Replace("{bytes}", "8192")) ||
            !Literal(settings.SpeedIPv4, AddressFamily.InterNetwork) || !Literal(settings.SpeedIPv6, AddressFamily.InterNetworkV6))
            throw new InvalidDataException("The speed URL and IP literals are invalid.");
        return settings;
    }

    private static bool Https(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.UserInfo.Length == 0;

    private static bool Literal(string? value, AddressFamily family) => value is not null &&
        (value.Length == 0 || (IPAddress.TryParse(value, out var address) && address.AddressFamily == family));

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

    internal static bool DarkSystem
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
    }
}
