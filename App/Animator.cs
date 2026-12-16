using System.Diagnostics;

namespace NetSwitch;

internal static class UiAnimator
{
    private sealed class Entry(long startTicks, int durationMs, Action<float> onFrame, Action? onComplete)
    {
        internal readonly long StartTicks = startTicks;
        internal readonly int DurationMs = Math.Max(1, durationMs);
        internal readonly Action<float> OnFrame = onFrame;
        internal readonly Action? OnComplete = onComplete;
    }

    private static readonly Dictionary<object, Entry> Active = [];
    private static readonly System.Windows.Forms.Timer Timer = CreateTimer();

    private static System.Windows.Forms.Timer CreateTimer()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 16 };
        timer.Tick += (_, _) => Step();
        return timer;
    }

    internal static void Run(object key, int durationMs, Action<float> onFrame, Action? onComplete = null)
    {
        Active[key] = new Entry(Stopwatch.GetTimestamp(), durationMs, onFrame, onComplete);
        if (!Timer.Enabled) Timer.Start();
    }

    internal static void Cancel(object key)
    {
        Active.Remove(key);
        if (Active.Count == 0 && Timer.Enabled) Timer.Stop();
    }

    internal static void CancelAll()
    {
        Active.Clear();
        if (Timer.Enabled) Timer.Stop();
    }

    internal static float EaseOutCubic(float t)
    {
        var u = 1f - Math.Clamp(t, 0f, 1f);
        return 1f - u * u * u;
    }

    internal static float Lerp(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);

    internal static Color LerpColor(Color a, Color b, float t)
    {
        var k = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * k),
            (int)Math.Round(a.R + (b.R - a.R) * k),
            (int)Math.Round(a.G + (b.G - a.G) * k),
            (int)Math.Round(a.B + (b.B - a.B) * k));
    }

    private static void Step()
    {
        if (Active.Count == 0) { Timer.Stop(); return; }
        var now = Stopwatch.GetTimestamp();
        var completed = new List<(object Key, Action? Callback)>();
        foreach (var pair in Active.ToArray())
        {
            var entry = pair.Value;
            var elapsedMs = Stopwatch.GetElapsedTime(entry.StartTicks, now).TotalMilliseconds;
            var raw = (float)Math.Clamp(elapsedMs / entry.DurationMs, 0.0, 1.0);
            var eased = EaseOutCubic(raw);
            try { entry.OnFrame(eased); }
            catch { completed.Add((pair.Key, null)); continue; }
            if (raw >= 1f) completed.Add((pair.Key, entry.OnComplete));
        }

        foreach (var (key, callback) in completed)
        {
            Active.Remove(key);
            try { callback?.Invoke(); } catch { }
        }
        if (Active.Count == 0 && Timer.Enabled) Timer.Stop();
    }
}
