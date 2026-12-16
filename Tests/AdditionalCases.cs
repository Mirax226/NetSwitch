using NetSwitch.Core;

internal static class AdditionalCases
{
    internal static IEnumerable<(string, Action)> Build()
    {
        yield return ("Quality smooths direct measurements and redistributes absent speed", () =>
        {
            var window = new QualityWindow("a");
            var now = DateTimeOffset.UtcNow;
            var settings = new Settings();
            Quality? result = null;
            for (var i = 0; i < 4; i++)
                result = window.Add(settings, new(2, 2, 1, 1, [40 + i, 50 + i], true, false, now.AddSeconds(i * 5)), null);
            Require(result is { Status: Health.Excellent, Mbps: null, Loss: 0, Jitter: 1, IPv4: true, IPv6: false });
            Require(result!.State.Score is > 85 and <= 100 && result.State.Samples == 4);
        });
        yield return ("One unavailable destination cannot declare a link offline", () =>
        {
            var quality = new QualityWindow("a").Add(new(), new(2, 1, 1, 1, [20], true, false, DateTimeOffset.UtcNow), null);
            Require(quality.Status == Health.Poor && quality.State.Failures == 0 && quality.Loss == 50);
        });
        yield return ("Loss threshold and poor latency sustained", () =>
        {
            var window = new QualityWindow("a");
            var settings = new Settings();
            var now = DateTimeOffset.UtcNow;
            Quality? result = null;
            for (var i = 0; i < 3; i++)
                result = window.Add(settings, new(2, 2, 2, 1, [420, 470], true, false, now.AddSeconds(i * 5)), null);
            Require(result?.State.Poor == 3 && result.Status == Health.Poor);
        });
        yield return ("Low throughput is poor and stale throughput is unknown", () =>
        {
            var window = new QualityWindow("a");
            var now = DateTimeOffset.UtcNow;
            var sample = new Cycle(2, 2, 2, 2, [10, 12], true, false, now);
            Require(window.Add(new(), sample, (now, 0.1)).Status == Health.Poor);
            Require(window.Add(new(), sample with { At = now.AddSeconds(121) }, (now, 0.1)).Mbps is null);
        });
        yield return ("Outage and subsequent recovery update state", () =>
        {
            var window = new QualityWindow("a");
            var settings = new Settings();
            var now = DateTimeOffset.UtcNow;
            var down = new Cycle(2, 2, 0, 0, [10, 11], false, false, now);
            Require(window.Add(settings, down, null).Status == Health.Checking);
            Require(window.Add(settings, down with { At = now.AddSeconds(5) }, null).Status == Health.Offline);
            Require(window.Add(settings, down with { At = now.AddSeconds(10), Https = 1, IPv4 = true }, null).Status == Health.Recovering);
        });
        yield return ("Unknown resets history and does not count as a failed probe", () =>
        {
            var window = new QualityWindow("a");
            var result = window.Add(new(), new(0, 0, 0, 0, [], false, false, DateTimeOffset.UtcNow), null);
            Require(result.Status == Health.Unknown && !result.State.Known && result.State.Failures == 0);
        });
        yield return ("Minimum validated sample count protects smart selection", () =>
        {
            var settings = new Settings { MinimumSamples = 8 };
            Require(new SwitchPolicy().Choose(settings, [new("a", 95, 4, 0, 0, 4)], null, DateTimeOffset.UtcNow, null) is null);
        });
        yield return ("Adapter removal falls back and adapter reappearance respects confirmation", () =>
        {
            var policy = new SwitchPolicy();
            var settings = new Settings { Mode = Mode.Priority };
            var now = DateTimeOffset.UtcNow;
            var b = new NetworkState("b", 65, 4, 0, 0, 4);
            Require(policy.Choose(settings, [b], "a", now, now) == "b");
            Require(policy.Choose(settings, [new("a", 80, 2, 0, 0, 2), b], "b", now, null) is null);
        });
        yield return ("Reordering priority changes the selected healthy fallback", () =>
        {
            var policy = new SwitchPolicy();
            var settings = new Settings { Mode = Mode.Priority };
            var now = DateTimeOffset.UtcNow;
            var offline = new NetworkState("a", null, 0, 2, 0, 4);
            var b = new NetworkState("b", 65, 4, 0, 0, 4);
            var c = new NetworkState("c", 85, 4, 0, 0, 4);
            Require(policy.Choose(settings, [offline, b, c], "a", now, null) == "b");
            Require(policy.Choose(settings, [offline, c, b], "a", now, null) == "c");
        });
        yield return ("All-offline state recovers only after enough healthy cycles", () =>
        {
            var policy = new SwitchPolicy();
            var now = DateTimeOffset.UtcNow;
            var down = new NetworkState("a", null, 0, 2, 0, 4);
            var recovering = new NetworkState("b", 88, 3, 0, 0, 4);
            Require(policy.Choose(new(), [down, recovering], "a", now, null) is null);
            Require(policy.Choose(new(), [down, recovering with { Healthy = 4 }], "a", now, null) == "b");
        });
        yield return ("Settings and adapter overrides round-trip as UTF-8 JSON", () => WithFolder(path =>
        {
            var settings = new Settings { Mode = Mode.Manual, ManualAdapterId = "a", Priority = ["b", "a"] };
            settings.Adapters["a"] = new("شبکه", false, true);
            JsonFile.Write(path, settings);
            var reloaded = JsonFile.Read<Settings>(path)!;
            Require(reloaded.Mode == Mode.Manual && reloaded.ManualAdapterId == "a");
            Require(reloaded.Priority.SequenceEqual(settings.Priority) && reloaded.Adapters["a"] == settings.Adapters["a"]);
            Require(!File.Exists(path + ".tmp"));
        }));
        yield return ("Invalid journal refuses mutation", () => WithFolder(path =>
        {
            File.WriteAllText(path, "null");
            var table = Sample();
            Reject<InvalidDataException>(() => Switch(table, path, "b"));
            Require(table.Writes == 0 && table.Winner(2) == "a");
        }));
        yield return ("Dual-stack switching preserves unmanaged default and restores original metrics", () => WithFolder(path =>
        {
            var table = Sample();
            var baseline = table.Signature();
            Switch(table, path, "b");
            Require(table.Winner(2) == "b" && table.Winner(23) == "b");
            Require(table.Read().Where(row => row.Key.AdapterId == "vpn").All(row => row.Metric == 900));
            new RouteTransaction(table, path).Restore();
            Require(table.Signature() == baseline && !File.Exists(path));
        }));
        yield return ("Unproven IPv6 family retains its existing default", () => WithFolder(path =>
        {
            var table = Sample();
            new RouteTransaction(table, path).Switch("b", ["a", "b"], [2], () => table.Winner(2) == "b");
            Require(table.Winner(2) == "b" && table.Winner(23) == "a");
            Require(table.Read().Where(row => row.Key.Family == 23).All(row => row.Metric is 5 or 50 or 900));
        }));
        yield return ("Failed output verification restores all metrics", () => WithFolder(path =>
        {
            var table = Sample();
            var before = table.Signature();
            Reject<InvalidOperationException>(() => new RouteTransaction(table, path)
                .Switch("b", ["a", "b"], [2, 23], () => false));
            Require(table.Signature() == before && !File.Exists(path));
        }));
        yield return ("Partial native failure is rolled back", () => WithFolder(path =>
        {
            var table = Sample();
            var before = table.Signature();
            table.FailOnWrite = 2;
            Reject<IOException>(() => Switch(table, path, "b"));
            Require(table.Writes > 2 && table.Signature() == before && !File.Exists(path));
        }));
        yield return ("Rollback preserves a prior successful switch and its original journal", () => WithFolder(path =>
        {
            var table = Sample();
            var original = table.Signature();
            Switch(table, path, "b");
            var committed = table.Signature();
            Reject<InvalidOperationException>(() => new RouteTransaction(table, path)
                .Switch("a", ["a", "b"], [2, 23], () => false));
            Require(table.Signature() == committed && File.Exists(path));
            new RouteTransaction(table, path).Restore();
            Require(table.Signature() == original && !File.Exists(path));
        }));
        yield return ("Unmanaged VPN precedence blocks all writes", () => WithFolder(path =>
        {
            var table = Sample();
            table.Set("vpn", 23, 0);
            Reject<InvalidOperationException>(() => Switch(table, path, "b"));
            Require(table.Writes == 0 && !File.Exists(path));
        }));
        yield return ("An active unmanaged default cannot be displaced by lowering a managed metric", () => WithFolder(path =>
        {
            var table = Sample();
            table.Set("vpn", 2, 25);
            table.Set("a", 2, 30);
            var before = table.Signature();
            Require(table.Winner(2) == "vpn");
            Reject<InvalidOperationException>(() => Switch(table, path, "b"));
            Require(table.Writes == 0 && table.Signature() == before && !File.Exists(path));
        }));
        yield return ("Recovery after partial crash returns to original routes", () => WithFolder(path =>
        {
            var table = Sample();
            var row = table.Read().First(item => item.Key.AdapterId == "a");
            var change = new RouteChange(row.Key, row.Metric, 200);
            JsonFile.Write(path, new RouteJournal([], [change]));
            table.Replace(change);
            var restarted = new RouteTransaction(table, path);
            restarted.Restore();
            Require(table.Read().Single(item => item.Key == row.Key).Metric == row.Metric);
            Require(!restarted.RecoveryPending);
        }));
        yield return ("Failed crash recovery preserves the file and external metric", () => WithFolder(path =>
        {
            var table = Sample();
            var row = table.Read().First(item => item.Key.AdapterId == "a");
            JsonFile.Write(path, new RouteJournal([], [new(row.Key, row.Metric, 200)]));
            table.Set("a", row.Key.Family, 300);
            var transaction = new RouteTransaction(table, path);
            Reject<InvalidOperationException>(transaction.Restore);
            Require(transaction.RecoveryPending && table.Read().Single(item => item.Key == row.Key).Metric == 300);
        }));
        yield return ("50 full dual-stack metric switch and restore cycles in simulated routing table", () => WithFolder(path =>
        {
            var table = Sample();
            var original = table.Signature();
            for (var count = 0; count < 50; count++)
            {
                Switch(table, path, "b");
                Switch(table, path, "a");
                new RouteTransaction(table, path).Restore();
                Require(table.Signature() == original && !File.Exists(path));
            }
        }));
        yield return ("Proxy-aware switching updates InterfaceMetric and restores AutomaticMetric", () => WithFolder(path =>
        {
            var table = new RouteMemory([
                new(new("usb", 2, "10.0.0.1"), 0, 25, true),
                new(new("eth", 2, "192.168.1.1"), 0, 35, true),
                new(new("wifi", 2, "192.168.0.1"), 0, 55, true)
            ]);
            var original = table.Signature();
            new RouteTransaction(table, path).Switch("eth", ["usb", "eth", "wifi"], [2],
                () => table.Winner(2) == "eth" && table.InterfaceWinner(2) == "eth");
            Require(table.InterfaceWinner(2) == "eth");
            Require(table.Read().Single(r => r.Key.AdapterId == "eth").InterfaceMetric == 5);
            Require(!table.Read().Single(r => r.Key.AdapterId == "eth").AutomaticMetric);
            // Switching again from eth (5) to wifi demotes eth to >= 55 and promotes wifi to 5.
            new RouteTransaction(table, path).Switch("wifi", ["usb", "eth", "wifi"], [2],
                () => table.Winner(2) == "wifi" && table.InterfaceWinner(2) == "wifi");
            Require(table.InterfaceWinner(2) == "wifi");
            Require(table.Read().Single(r => r.Key.AdapterId == "wifi").InterfaceMetric == 5);
            Require(table.Read().Single(r => r.Key.AdapterId == "eth").InterfaceMetric >= 55);
            new RouteTransaction(table, path).Restore();
            Require(table.Signature() == original && !File.Exists(path));
        }));
        yield return ("Reconnected adapter reset to baseline metric still allows automatic recovery", () => WithFolder(path =>
        {
            var table = new RouteMemory([
                new(new("eth", 2, "192.168.1.1"), 0, 35, true),
                new(new("wifi", 2, "192.168.0.1"), 0, 25, true)
            ]);
            var original = table.Signature();
            new RouteTransaction(table, path).Switch("eth", ["eth", "wifi"], [2], () => table.InterfaceWinner(2) == "eth");
            // Simulate Windows resetting eth back to its original automatic metric after cable/adapter reconnect
            table.ReplaceInterface(new(new("eth", 2), new(5, false), new(35, true)));
            new RouteTransaction(table, path).Switch("eth", ["eth", "wifi"], [2], () => table.InterfaceWinner(2) == "eth");
            Require(table.InterfaceWinner(2) == "eth");
            new RouteTransaction(table, path).Restore();
            Require(table.Signature() == original && !File.Exists(path));
        }));
    }

    private static void Switch(RouteMemory table, string path, string target) =>
        new RouteTransaction(table, path).Switch(target, ["a", "b"], [2, 23],
            () => table.Winner(2) == target && table.Winner(23) == target);

    private static RouteMemory Sample() => new([
        new(new("a", 2, "10.1.0.1"), 5, 15), new(new("b", 2, "10.2.0.1"), 50, 20),
        new(new("a", 23, "fe80::a"), 5, 15), new(new("b", 23, "fe80::b"), 50, 20),
        new(new("vpn", 2, "192.0.2.1"), 900, 0), new(new("vpn", 23, "fe80::c"), 900, 0)
    ]);

    private static void WithFolder(Action<string> run)
    {
        var folder = Directory.CreateTempSubdirectory("NetSwitch-tests-");
        var path = Path.Combine(folder.FullName, "journal.json");
        try { run(path); }
        finally
        {
            File.Delete(path + ".tmp");
            File.Delete(path);
            folder.Delete();
        }
    }

    private static void Require(bool expected)
    {
        if (!expected) throw new InvalidOperationException("Expected condition failed.");
    }

    private static void Reject<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}");
    }

    private sealed class RouteMemory(IEnumerable<DefaultRoute> basis) : IRouteStore
    {
        private readonly Dictionary<RouteKey, DefaultRoute> routes = basis.ToDictionary(item => item.Key);
        internal int Writes { get; private set; }
        internal int FailOnWrite { get; set; }
        public IReadOnlyList<DefaultRoute> Read() => routes.Values.ToArray();
        public void Replace(RouteChange change)
        {
            Writes++;
            if (Writes == FailOnWrite) throw new IOException("Synthetic route write rejected");
            var route = routes[change.Key];
            if (route.Metric != change.Before) throw new InvalidOperationException("Concurrent metric change");
            routes[change.Key] = route with { Metric = change.After };
        }
        public void ReplaceInterface(InterfaceChange change)
        {
            Writes++;
            if (Writes == FailOnWrite) throw new IOException("Synthetic interface write rejected");
            var keys = routes.Keys.Where(key => key.AdapterId == change.Key.AdapterId && key.Family == change.Key.Family).ToArray();
            if (keys.Length == 0) throw new InvalidOperationException("Missing interface");
            foreach (var key in keys)
            {
                var route = routes[key];
                var matches = change.Before.Automatic ? route.AutomaticMetric : !route.AutomaticMetric && route.InterfaceMetric == change.Before.Metric;
                if (!matches) throw new InvalidOperationException("Concurrent interface metric change");
                var newMetric = change.After.Automatic ? change.After.Metric : change.After.Metric;
                routes[key] = route with { InterfaceMetric = newMetric, AutomaticMetric = change.After.Automatic };
            }
        }
        internal void Set(string adapter, int family, uint metric)
        {
            var route = routes.Values.Single(item => item.Key.AdapterId == adapter && item.Key.Family == family);
            routes[route.Key] = route with { Metric = metric };
        }
        internal string? Winner(int family) => routes.Values.Where(item => item.Key.Family == family)
            .MinBy(item => item.Metric + item.InterfaceMetric)?.Key.AdapterId;
        internal string? InterfaceWinner(int family) => routes.Values.Where(item => item.Key.Family == family)
            .MinBy(item => item.InterfaceMetric)?.Key.AdapterId;
        internal string Signature() => string.Join('|', routes.Values.Select(row => $"{row.Key}:{row.Metric}:{row.InterfaceMetric}:{row.AutomaticMetric}"));
    }
}
