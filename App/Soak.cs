using System.Diagnostics;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class Soak(string destination, int seconds)
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double ready, previousTick, worstTick, peakMemory, latestMemory, firstCpu, windowCpu;
    private double windowTime, peakCpu;
    private double privateMemory;
    private bool trayVisible;
    private int menuItems;
    private int cycles, adapters, sampleCount, nextSample = 1;
    private readonly List<string> errors = [];

    internal void Ready(bool hasTrayIcon, int trayItems)
    {
        trayVisible = hasTrayIcon;
        menuItems = trayItems;
        ready = clock.Elapsed.TotalSeconds;
        using var process = Process.GetCurrentProcess();
        firstCpu = windowCpu = process.TotalProcessorTime.TotalSeconds;
        windowTime = ready;
    }

    internal void Cycle(int count) { cycles++; adapters = Math.Max(adapters, count); }

    internal void Error(Exception error)
    {
        if (errors.Count < 20) errors.Add(error.GetType().Name + ": " + error.Message);
    }

    internal bool Tick()
    {
        if (ready <= 0) return false;
        var now = clock.Elapsed.TotalSeconds;
        if (previousTick > 0) worstTick = Math.Max(worstTick, now - previousTick);
        previousTick = now;
        var elapsed = now - ready;
        var finished = elapsed >= seconds;
        if (!finished && elapsed < nextSample) return false;
        nextSample += 10;
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime.TotalSeconds;
        latestMemory = process.WorkingSet64 / 1048576.0;
        privateMemory = process.PrivateMemorySize64 / 1048576.0;
        peakMemory = Math.Max(peakMemory, latestMemory);
        peakCpu = Math.Max(peakCpu, 100 * (cpu - windowCpu) / (Math.Max(.001, now - windowTime) * Environment.ProcessorCount));
        windowCpu = cpu;
        windowTime = now;
        sampleCount++;
        JsonFile.Write(destination, new
        {
            Completed = finished, ElapsedSeconds = elapsed, StartupSecondsFromManagedEntry = ready, Cycles = cycles,
            Adapters = adapters, Samples = sampleCount, WorkingSetMiB = latestMemory, PeakWorkingSetMiB = peakMemory,
            PrivateMemoryMiB = privateMemory, TrayIconCreated = trayVisible, TrayMenuItems = menuItems,
            AverageCpuPercent = 100 * (cpu - firstCpu) / (elapsed * Environment.ProcessorCount),
            PeakSampleCpuPercent = peakCpu, LogicalProcessors = Environment.ProcessorCount,
            WorstUiTimerGapMs = worstTick * 1000, Errors = errors
        });
        return finished;
    }
}
