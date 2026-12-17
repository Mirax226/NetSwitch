using System.Diagnostics;
using System.Media;
using System.Runtime.InteropServices;

namespace NetSwitch;

internal static class StartupTaskManager
{
    private const string TaskName = "NetSwitchAutoStart";

    internal static bool IsInstalled()
    {
        var (ok, _) = NetworkTools.RunProcess("schtasks", $"/Query /TN \"{TaskName}\"", 4000);
        return ok;
    }

    internal static (bool Ok, string Message) InstallElevatedTask(string exePath)
    {
        if (!Program.Elevated)
            return (false, "Enable Switching (Administrator access) once to install the no-UAC startup task.");
        var args = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" --tray --arm\" /SC ONLOGON /RL HIGHEST /F";
        var (ok, output) = NetworkTools.RunProcess("schtasks", args, 6000);
        return ok ? (true, "Installed seamless Administrator startup task (no UAC prompt on login).") : (false, output);
    }

    internal static (bool Ok, string Message) RemoveElevatedTask()
    {
        var (ok, output) = NetworkTools.RunProcess("schtasks", $"/Delete /TN \"{TaskName}\" /F", 5000);
        return ok ? (true, "Removed Administrator startup task.") : (false, output);
    }
}

internal static class GlobalHotkeyHelper
{
    internal const int HotkeyId = 0x4E53; // "NS"
    internal const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;

    internal static bool TryRegister(IntPtr hwnd, string shortcut)
    {
        Unregister(hwnd);
        if (!TryParse(shortcut, out var mods, out var vk)) return false;
        return RegisterHotKey(hwnd, HotkeyId, mods | ModNoRepeat, vk);
    }

    internal static void Unregister(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) _ = UnregisterHotKey(hwnd, HotkeyId);
    }

    internal static bool TryParse(string? shortcut, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(shortcut)) return false;
        foreach (var raw in shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || raw.Equals("Control", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModControl;
            else if (raw.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModAlt;
            else if (raw.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModShift;
            else if (Enum.TryParse<Keys>(raw, ignoreCase: true, out var key))
                vk = (uint)key;
        }
        return modifiers != 0 && vk != 0;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

internal static class SoundCue
{
    internal static void PlaySwitch() => Task.Run(() => PlayChime([(587.33, 65), (880.0, 95)], 0.14));
    internal static void PlayAlert() => Task.Run(() => PlayChime([(440.0, 80), (349.23, 110)], 0.14));

    private static void PlayChime((double Freq, int Ms)[] notes, double volume)
    {
        try
        {
            const int sampleRate = 22050;
            var totalSamples = notes.Sum(n => (int)(sampleRate * n.Ms / 1000.0));
            using var ms = new MemoryStream(44 + totalSamples * 2);
            using var bw = new BinaryWriter(ms);

            // Standard PCM WAV header
            bw.Write("RIFF"u8.ToArray());
            bw.Write(36 + totalSamples * 2);
            bw.Write("WAVE"u8.ToArray());
            bw.Write("fmt "u8.ToArray());
            bw.Write(16);
            bw.Write((short)1);
            bw.Write((short)1);
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2);
            bw.Write((short)2);
            bw.Write((short)16);
            bw.Write("data"u8.ToArray());
            bw.Write(totalSamples * 2);

            foreach (var (freq, durMs) in notes)
            {
                var count = (int)(sampleRate * durMs / 1000.0);
                for (var i = 0; i < count; i++)
                {
                    var env = Math.Sin(Math.PI * i / Math.Max(1, count)); // smooth sine fade-in/out
                    var sample = Math.Sin(2.0 * Math.PI * freq * i / sampleRate) * volume * env;
                    bw.Write((short)Math.Clamp(sample * short.MaxValue, short.MinValue, short.MaxValue));
                }
            }

            ms.Position = 0;
            using var player = new SoundPlayer(ms);
            player.PlaySync();
        }
        catch { }
    }
}

internal static class FullscreenDetector
{
    internal static bool IsFullscreenAppActive()
    {
        try
        {
            return SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3; // QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN
        }
        catch { return false; }
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);
}

internal static class SwitchHookRunner
{
    internal static void RunAsync(string commandTemplate, string adapter, string previous, string reason, bool metered)
    {
        if (string.IsNullOrWhiteSpace(commandTemplate)) return;
        var expanded = commandTemplate
            .Replace("%ADAPTER%", SanitizeToken(adapter), StringComparison.OrdinalIgnoreCase)
            .Replace("%PREVIOUS%", SanitizeToken(previous), StringComparison.OrdinalIgnoreCase)
            .Replace("%REASON%", SanitizeToken(reason), StringComparison.OrdinalIgnoreCase)
            .Replace("%METERED%", metered ? "true" : "false", StringComparison.OrdinalIgnoreCase);

        _ = Task.Run(() =>
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo("cmd.exe", $"/c {expanded}")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
                proc?.WaitForExit(15000);
            }
            catch { }
        });
    }

    private static string SanitizeToken(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return string.Concat(value.Where(c => c is not ('&' or '|' or ';' or '>' or '<' or '^' or '%' or '"' or '\r' or '\n')));
    }
}
