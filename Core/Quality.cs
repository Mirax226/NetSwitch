namespace NetSwitch.Core;

public enum Health { Excellent, Good, Fair, Poor, Offline, Checking, Recovering, Unknown }
public sealed record Cycle(int Attempts, int Replies, int Https, int Dns, double[] RoundTrips,
    bool IPv4, bool IPv6, DateTimeOffset At);
public sealed record Quality(NetworkState State, Health Status, double? Latency, double? Loss, double? Jitter,
    double? Mbps, bool? Dns, bool? Https, bool IPv4, bool IPv6);

public sealed class QualityWindow(string id)
{
    private readonly Queue<Cycle> window = new();
    private int failures;
    private int poor;
    private int healthy;
    private double? smoothed;

    public Quality Add(Settings settings, Cycle sample, (DateTimeOffset At, double Mbps)? speed)
    {
        if (sample.Attempts == 0)
        {
            window.Clear();
            smoothed = null;
            healthy = poor = failures = 0;
            return new(new(id, null, 0, 0, 0, 0, false), Health.Unknown, null, null, null, null,
                null, null, false, false);
        }

        window.Enqueue(sample);
        while (window.Count > Math.Max(6, settings.MinimumSamples) ||
               (sample.At - window.Peek().At).TotalSeconds > settings.IntervalSeconds * Math.Max(8, settings.MinimumSamples * 2))
            window.Dequeue();

        var currentRtts = sample.RoundTrips;
        var samples = window.SelectMany(item => item.RoundTrips).ToArray();
        double? latency = samples.Length == 0 ? null : samples.Average();
        var means = window.Where(item => item.RoundTrips.Length != 0).Select(item => item.RoundTrips.Average()).ToArray();
        double? jitter = means.Length < 2 ? null : means.Zip(means.Skip(1), (a, b) => Math.Abs(b - a)).Average();
        var loss = 1 - (double)window.Sum(item => item.Replies) / window.Sum(item => item.Attempts);
        var mbps = sample.Https > 0 && speed is { } recent &&
            (sample.At - recent.At).TotalSeconds <= settings.SpeedIntervalSeconds * 2 ? recent.Mbps : (double?)null;
        var instantaneousLoss = 100.0 * (sample.Attempts - sample.Replies) / sample.Attempts;
        var reachable = sample.Https > 0;
        var degraded = reachable && (instantaneousLoss >= settings.PoorLossPercent ||
            (currentRtts.Length > 0 && currentRtts.Average() >= settings.PoorLatencyMs) ||
            (mbps.HasValue && mbps.Value < settings.MinimumMbps));
        failures = reachable ? 0 : failures + 1;
        poor = degraded ? poor + 1 : 0;
        healthy = reachable && !degraded ? healthy + 1 : 0;

        if (reachable)
        {
            var weighted = 35 * (1 - loss);
            var weight = 35;
            if (latency is { } rtt) { weighted += 25 * (1 - Math.Clamp(rtt / 800, 0, 1)); weight += 25; }
            if (jitter is { } variation) { weighted += 15 * (1 - Math.Clamp(variation / 160, 0, 1)); weight += 15; }
            if (mbps is { } rate) { weighted += 25 * Math.Clamp(Math.Log2(1 + rate) / Math.Log2(51), 0, 1); weight += 25; }
            var score = 100 * weighted / weight;
            smoothed = smoothed is { } prior ? prior * 0.6 + score * 0.4 : score;
        }
        else if (failures >= settings.OfflineCycles) smoothed = null;

        var resultScore = reachable && smoothed is { } value ? (int?)Math.Round(value) : null;
        var status = failures >= settings.OfflineCycles ? Health.Offline
            : !reachable ? Health.Checking
            : degraded ? Health.Poor
            : healthy < settings.RecoveryCycles ? Health.Recovering
            : resultScore >= 85 ? Health.Excellent : resultScore >= 70 ? Health.Good : resultScore >= 50 ? Health.Fair : Health.Poor;
        return new(new(id, resultScore, healthy, failures, poor, window.Count(item => item.Https > 0)), status,
            reachable ? latency : null, loss * 100, reachable ? jitter : null, mbps,
            sample.Dns > 0, reachable, sample.IPv4, sample.IPv6);
    }
}
