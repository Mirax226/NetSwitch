using System.Diagnostics;
using System.Media;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using NetSwitch.Core;

namespace NetSwitch;

internal static class StartupTaskManager
{
    private const string TaskName = "NetSwitchAutoStart";

    internal static bool IsInstalled()
    {
        var (ok, _) = NetworkTools.RunProcess("schtasks", $"/Query /TN \"{TaskName}\"", 4000);
        return ok;
    }

    internal static string BuildTaskXml(string exePath, string? userSid = null)
    {
        var sid = string.IsNullOrWhiteSpace(userSid)
            ? (WindowsIdentity.GetCurrent().User?.Value ?? "")
            : userSid.Trim();
        var userElement = string.IsNullOrWhiteSpace(sid)
            ? ""
            : $"<UserId>{SecurityElement.Escape(sid)}</UserId>";
        var workDir = Path.GetDirectoryName(exePath) ?? "";
        var workDirElement = string.IsNullOrWhiteSpace(workDir)
            ? ""
            : $"<WorkingDirectory>{SecurityElement.Escape(workDir)}</WorkingDirectory>";

        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <Delay>PT5S</Delay>
      {userElement}
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      {userElement}
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>false</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{SecurityElement.Escape(exePath)}</Command>
      <Arguments>--tray --arm</Arguments>
      {workDirElement}
    </Exec>
  </Actions>
</Task>
""";
    }

    internal static (bool Ok, string Message) InstallElevatedTask(string exePath)
    {
        if (!Program.Elevated)
            return (false, "Enable Switching (Administrator access) once to install the no-UAC startup task.");
        var xmlPath = Path.Combine(Path.GetTempPath(), $"netswitch-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(xmlPath, BuildTaskXml(exePath), Encoding.Unicode);
            var (ok, output) = NetworkTools.RunProcess("schtasks", $"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F", 6000);
            return ok ? (true, "Installed seamless Administrator startup task (no UAC prompt on login).") : (false, output);
        }
        finally
        {
            try { if (File.Exists(xmlPath)) File.Delete(xmlPath); } catch { }
        }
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
    private const int SampleRate = 22050;
    private const int MaxCustomWavBytes = 5 * 1024 * 1024;

    internal static void PlaySwitch(int volumePercent = 70) =>
        PlayBuiltInAsync("Switch", volumePercent);

    internal static void PlayAlert(int volumePercent = 70) =>
        PlayDisconnect("SoftChime", volumePercent, null);

    internal static void PlayDisconnect(string? soundId, int volumePercent, string? customWavPath = null)
    {
        var clampedVol = Math.Clamp(volumePercent, 0, 100);
        if (clampedVol <= 0 || string.Equals(soundId, "None", StringComparison.OrdinalIgnoreCase))
            return;

        if (string.Equals(soundId, "Custom", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(customWavPath) && File.Exists(customWavPath))
        {
            var path = customWavPath;
            _ = Task.Run(() => PlayCustomWav(path, clampedVol));
            return;
        }

        PlayBuiltInAsync(string.IsNullOrWhiteSpace(soundId) ? "SoftChime" : soundId, clampedVol);
    }

    internal static byte[] BuildWaveBytes(string soundId, int volumePercent)
    {
        var clampedVol = Math.Clamp(volumePercent, 0, 100);
        if (clampedVol <= 0 || string.Equals(soundId, "None", StringComparison.OrdinalIgnoreCase))
            return [];

        var notes = soundId switch
        {
            "Switch" => new (double Freq, int Ms)[] { (587.33, 65), (880.0, 95) },
            "DoubleBeep" => new (double Freq, int Ms)[] { (780.0, 70), (0, 55), (620.0, 95) },
            "AlertPulse" => new (double Freq, int Ms)[] { (660.0, 65), (0, 45), (554.37, 65), (0, 45), (440.0, 110) },
            "RadarPing" => new (double Freq, int Ms)[] { (330.0, 90), (660.0, 140) },
            "UrgentTone" => new (double Freq, int Ms)[] { (880.0, 85), (0, 35), (880.0, 85), (0, 35), (587.33, 130) },
            _ => new (double Freq, int Ms)[] { (523.25, 80), (392.0, 120) } // SoftChime
        };

        var gain = VolumeToGain(clampedVol);
        var totalSamples = notes.Sum(n => (int)(SampleRate * n.Ms / 1000.0));
        using var ms = new MemoryStream(44 + totalSamples * 2);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8.ToArray());
        bw.Write(36 + totalSamples * 2);
        bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray());
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(SampleRate);
        bw.Write(SampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8.ToArray());
        bw.Write(totalSamples * 2);

        foreach (var (freq, durMs) in notes)
        {
            var count = (int)(SampleRate * durMs / 1000.0);
            for (var i = 0; i < count; i++)
            {
                if (freq <= 0)
                {
                    bw.Write((short)0);
                    continue;
                }
                var env = Math.Sin(Math.PI * i / Math.Max(1, count));
                var sample = Math.Sin(2.0 * Math.PI * freq * i / SampleRate) * gain * env;
                bw.Write((short)Math.Clamp(Math.Round(sample * short.MaxValue), short.MinValue, short.MaxValue));
            }
        }
        bw.Flush();
        return ms.ToArray();
    }

    internal static byte[]? ScalePcm16Wav(byte[] wavBytes, double gain)
    {
        if (wavBytes is null || wavBytes.Length < 44) return null;
        if (wavBytes[0] != 'R' || wavBytes[1] != 'I' || wavBytes[2] != 'F' || wavBytes[3] != 'F' ||
            wavBytes[8] != 'W' || wavBytes[9] != 'A' || wavBytes[10] != 'V' || wavBytes[11] != 'E')
            return null;

        short audioFormat = 0;
        short bitsPerSample = 0;
        var dataOffset = -1;
        var dataSize = 0;
        var pos = 12;
        while (pos + 8 <= wavBytes.Length)
        {
            var c0 = wavBytes[pos];
            var c1 = wavBytes[pos + 1];
            var c2 = wavBytes[pos + 2];
            var c3 = wavBytes[pos + 3];
            var chunkSize = BitConverter.ToInt32(wavBytes, pos + 4);
            if (chunkSize < 0 || pos + 8 + chunkSize > wavBytes.Length) break;

            if (c0 == 'f' && c1 == 'm' && c2 == 't' && c3 == ' ' && chunkSize >= 16)
            {
                audioFormat = BitConverter.ToInt16(wavBytes, pos + 8);
                bitsPerSample = BitConverter.ToInt16(wavBytes, pos + 22);
            }
            else if (c0 == 'd' && c1 == 'a' && c2 == 't' && c3 == 'a')
            {
                dataOffset = pos + 8;
                dataSize = chunkSize;
                break;
            }
            pos += 8 + chunkSize + (chunkSize & 1);
        }

        if (audioFormat != 1 || bitsPerSample != 16 || dataOffset < 0 || dataSize <= 0)
            return null;

        var copy = (byte[])wavBytes.Clone();
        var clampedGain = Math.Clamp(gain, 0.0, 2.0);
        var end = Math.Min(copy.Length - 1, dataOffset + dataSize - 1);
        for (var i = dataOffset; i < end; i += 2)
        {
            var sample = BitConverter.ToInt16(copy, i);
            var scaled = (short)Math.Clamp(Math.Round(sample * clampedGain), short.MinValue, short.MaxValue);
            copy[i] = (byte)(scaled & 0xFF);
            copy[i + 1] = (byte)((scaled >> 8) & 0xFF);
        }
        return copy;
    }

    private static double VolumeToGain(int volumePercent) =>
        Math.Pow(Math.Clamp(volumePercent, 0, 100) / 100.0, 1.5) * 0.85;

    private static void PlayBuiltInAsync(string soundId, int volumePercent)
    {
        var bytes = BuildWaveBytes(soundId, volumePercent);
        if (bytes.Length == 0) return;
        _ = Task.Run(() =>
        {
            try
            {
                using var ms = new MemoryStream(bytes, writable: false);
                using var player = new SoundPlayer(ms);
                player.PlaySync();
            }
            catch { }
        });
    }

    private static void PlayCustomWav(string path, int volumePercent)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length == 0)
            {
                PlayBuiltInAsync("SoftChime", volumePercent);
                return;
            }
            if (fi.Length <= MaxCustomWavBytes)
            {
                var raw = File.ReadAllBytes(path);
                var scaled = ScalePcm16Wav(raw, Math.Pow(Math.Clamp(volumePercent, 0, 100) / 100.0, 1.5));
                if (scaled is not null)
                {
                    using var ms = new MemoryStream(scaled, writable: false);
                    using var player = new SoundPlayer(ms);
                    player.PlaySync();
                    return;
                }
            }
            using var fallback = new SoundPlayer(path);
            fallback.PlaySync();
        }
        catch
        {
            PlayBuiltInAsync("SoftChime", volumePercent);
        }
    }
}

internal static class NonActivatingWindow
{
    internal const int WsExTopMost = 0x00000008;
    internal const int WsExToolWindow = 0x00000080;
    internal const int WsExNoActivate = 0x08000000;
    internal const int WmMouseActivate = 0x0021;
    internal const int MaNoActivate = 3;

    private const int SwShowNoActivate = 4;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopMost = new(-1);

    internal static void ShowNoActivate(Form form)
    {
        if (form.IsDisposed) return;
        if (!form.IsHandleCreated) _ = form.Handle;
        if (!form.Visible) form.Show();
        ShowWindow(form.Handle, SwShowNoActivate);
        SetWindowPos(form.Handle, HwndTopMost, form.Left, form.Top, form.Width, form.Height,
            SwpNoActivate | SwpShowWindow);
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}

internal static class PopupPlacement
{
    internal static Size ComputeSize(Control control, int baseWidth, int baseHeight, int scalePercent)
    {
        var factor = Math.Clamp(scalePercent, 80, 150) / 100.0;
        var w = (int)Math.Round(ThemePalette.Scale(control, baseWidth) * factor);
        var h = (int)Math.Round(ThemePalette.Scale(control, baseHeight) * factor);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        return new Size(Math.Min(w, Math.Max(260, area.Width - 32)), Math.Min(h, Math.Max(64, area.Height - 32)));
    }

    internal static Point ComputeLocation(Rectangle workingArea, Size popupSize, Settings settings, int pad, Rectangle? avoidRect = null)
    {
        Point loc;
        if (string.Equals(settings.PopupPosition, "Custom", StringComparison.OrdinalIgnoreCase) &&
            settings.PopupCustomX is { } cx && settings.PopupCustomY is { } cy)
        {
            loc = ThemePalette.ClampToScreen(new Rectangle(cx, cy, popupSize.Width, popupSize.Height)).Location;
        }
        else
        {
            loc = settings.PopupPosition switch
            {
                "BottomLeft" => new Point(workingArea.Left + pad, workingArea.Bottom - popupSize.Height - pad),
                "TopRight" => new Point(workingArea.Right - popupSize.Width - pad, workingArea.Top + pad),
                "TopLeft" => new Point(workingArea.Left + pad, workingArea.Top + pad),
                "TopCenter" => new Point(workingArea.Left + (workingArea.Width - popupSize.Width) / 2, workingArea.Top + pad),
                "BottomCenter" => new Point(workingArea.Left + (workingArea.Width - popupSize.Width) / 2, workingArea.Bottom - popupSize.Height - pad),
                _ => new Point(workingArea.Right - popupSize.Width - pad, workingArea.Bottom - popupSize.Height - pad)
            };
        }

        var rect = new Rectangle(loc, popupSize);
        if (avoidRect is { } other && rect.IntersectsWith(other))
        {
            var gap = Math.Max(8, pad / 2);
            var inTopHalf = rect.Top < workingArea.Top + workingArea.Height / 2;
            var shiftedY = inTopHalf ? other.Bottom + gap : other.Top - popupSize.Height - gap;
            rect = new Rectangle(rect.X, Math.Clamp(shiftedY, workingArea.Top + pad / 2, Math.Max(workingArea.Top + pad / 2, workingArea.Bottom - popupSize.Height - pad / 2)), rect.Width, rect.Height);
        }

        return ThemePalette.ClampToScreen(rect).Location;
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
