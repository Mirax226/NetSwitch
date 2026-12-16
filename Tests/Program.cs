using NetSwitch.Core;

var config = new Settings();
var policy = new SwitchPolicy();
var now = DateTimeOffset.UtcNow;
NetworkState State(string id, int score = 80, int healthy = 4, int failures = 0, int poor = 0) =>
    new(id, score, healthy, failures, poor, 4);
void Is(string? expected, string? actual)
{
    if (expected != actual) throw new Exception($"Expected {expected ?? "<none>"}, got {actual ?? "<none>"}");
}
var cases = new (string Name, Action Run)[]
{
    ("Smart requires margin", () => Is(null, policy.Choose(config, [State("a"), State("b", 90)], "a", now, null))),
    ("Smart chooses sustained improvement", () => Is("b", policy.Choose(config, [State("a", 60), State("b")], "a", now, null))),
    ("Cooldown blocks elective switch", () => Is(null, policy.Choose(config, [State("a", 60), State("b")], "a", now, now))),
    ("Offline bypasses cooldown", () => Is("b", policy.Choose(config, [State("a", 80, 0, 2), State("b")], "a", now, now))),
    ("All offline leaves routing alone", () => Is(null, policy.Choose(config, [State("a", failures: 2), State("b", failures: 2)], "a", now, null))),
    ("Priority ignores faster fallback", () => Is(null, policy.Choose(config with { Mode = Mode.Priority }, [State("a", 55), State("b", 98)], "a", now, null))),
    ("Priority falls back after poor cycles", () => Is("b", policy.Choose(config with { Mode = Mode.Priority }, [State("a", 55, 0, poor: 3), State("b", 59)], "a", now, null))),
    ("Priority returns after recovery", () => Is("a", policy.Choose(config with { Mode = Mode.Priority }, [State("a", 55), State("b", 98)], "b", now, null))),
    ("Recovery must be consecutive", () => Is(null, policy.Choose(config with { Mode = Mode.Priority }, [State("a", healthy: 3), State("b")], "b", now, null))),
    ("Manual never switches automatically", () => Is(null, policy.Choose(config with { Mode = Mode.Manual }, [State("a", failures: 5), State("b")], "a", now, null))),
    ("50 simulated failover and recovery cycles", () =>
    {
        var clock = now;
        for (var cycle = 0; cycle < 50; cycle++)
        {
            Is("b", policy.Choose(config with { Mode = Mode.Priority }, [State("a", failures: 2), State("b")], "a", clock, clock));
            clock = clock.AddSeconds(35);
            Is("a", policy.Choose(config with { Mode = Mode.Priority }, [State("a"), State("b")], "b", clock, clock.AddSeconds(-35)));
        }
    })
};
var failures = 0;
var all = cases.Concat(AdditionalCases.Build()).ToArray();
foreach (var (name, run) in all)
{
    try { run(); Console.WriteLine($"PASS {name}"); }
    catch (Exception error) { failures++; Console.WriteLine($"FAIL {name}: {error.Message}"); }
}
Console.WriteLine($"Acceptance checks: {all.Length - failures} PASS / {failures} FAIL");
return failures == 0 ? 0 : 1;
