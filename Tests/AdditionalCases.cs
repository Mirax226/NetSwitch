using NetSwitch.Core;

internal static class AdditionalCases
{
    internal static IEnumerable<(string, Action)> Build()
    {
        yield return ("ScheduleEvaluator handles same-day windows, overnight wraps, days of week, and point triggers", () =>
        {
            var nightly = new ScheduleRule("r1", "Nightly", true, "02:00", "07:00", [], "mob", "Mobile", true);
            var overnightMon = new ScheduleRule("r2", "Late", true, "23:00", "07:00", [(int)DayOfWeek.Monday], "eth", "Fiber", true);
            var point = new ScheduleRule("r3", "SwitchAt2", true, "02:00", null, [], "mob", "Mobile", true);
            var disabled = new ScheduleRule("r4", "Off", false, "02:00", "07:00", [], "mob", "Mobile", true);

            // Tuesday 03:30 matches nightly
            var tue0330 = new DateTimeOffset(2026, 12, 15, 3, 30, 0, TimeSpan.Zero); // Tuesday
            Require(tue0330.DayOfWeek == DayOfWeek.Tuesday);
            Require(ScheduleEvaluator.IsInWindow(nightly, tue0330));
            Require(!ScheduleEvaluator.IsInWindow(disabled, tue0330));
            // Tuesday 03:30 ALSO matches Monday's overnight window (23:00 Mon -> 07:00 Tue)
            Require(ScheduleEvaluator.IsInWindow(overnightMon, tue0330));
            // Tuesday 23:30 must NOT match Monday's overnight window
            var tue2330 = new DateTimeOffset(2026, 12, 15, 23, 30, 0, TimeSpan.Zero);
            Require(!ScheduleEvaluator.IsInWindow(overnightMon, tue2330));
            // Monday 23:30 MUST match Monday's overnight window
            var mon2330 = new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.Zero);
            Require(ScheduleEvaluator.IsInWindow(overnightMon, mon2330));

            // Point trigger fires once per day within 15-min window
            var at0204 = new DateTimeOffset(2026, 12, 15, 2, 4, 0, TimeSpan.Zero);
            var fired = new Dictionary<string, DateOnly>();
            var ev1 = ScheduleEvaluator.Evaluate([point], at0204, fired);
            Require(ev1.TriggeredPointRule?.Id == "r3");
            fired["r3"] = DateOnly.FromDateTime(at0204.LocalDateTime);
            var ev2 = ScheduleEvaluator.Evaluate([point], at0204.AddMinutes(3), fired);
            Require(ev2.TriggeredPointRule is null);
        });
        yield return ("AppVersion and UpdateSourceParser parse SemVer, GitHub releases, manifests, hashes, and local packages", () =>
        {
            Require(AppVersion.IsNewer("2.3.0", "2.2.0"));
            Require(AppVersion.IsNewer("v2.10.0", "2.3.0"));
            Require(!AppVersion.IsNewer("2.3.0", "2.3.0"));
            Require(!AppVersion.IsNewer("2.2.9", "2.3.0"));

            var gh1 = UpdateSourceParser.NormalizeEndpoint("mirax/NetSwitch");
            Require(gh1.Kind == "GitHubReleases" && gh1.Resolved == "https://api.github.com/repos/mirax/NetSwitch/releases/latest");
            var gh2 = UpdateSourceParser.NormalizeEndpoint("https://github.com/mirax/NetSwitch/releases");
            Require(gh2.Kind == "GitHubReleases" && gh2.Resolved == "https://api.github.com/repos/mirax/NetSwitch/releases/latest");
            var cust = UpdateSourceParser.NormalizeEndpoint("https://example.com/update.json");
            Require(cust.Kind == "CustomManifest" && cust.Resolved == "https://example.com/update.json");
            var loc = UpdateSourceParser.NormalizeEndpoint(@"C:\Updates\NetSwitch");
            Require(loc.Kind == "LocalFolder");

            var ghJson = """{"tag_name":"v2.4.0","body":"Fast update","assets":[{"name":"SHA256SUMS.txt","browser_download_url":"https://dl/SHA256SUMS.txt","size":128},{"name":"NetSwitch-2.4.0-win-x64.zip","browser_download_url":"https://dl/NetSwitch-2.4.0-win-x64.zip","size":46000000}]}""";
            var parsedGh = UpdateSourceParser.ParseGitHubReleaseJson(ghJson);
            Require(parsedGh is { Version: "2.4.0", FileName: "NetSwitch-2.4.0-win-x64.zip", SumsUrl: "https://dl/SHA256SUMS.txt" });

            var hash = new string('A', 64);
            var sums = $"{hash}  NetSwitch-2.4.0-win-x64.zip\n";
            Require(UpdateSourceParser.ExtractHashFromSums(sums, "NetSwitch-2.4.0-win-x64.zip") == hash);
            Require(UpdateSourceParser.VerifySha256(hash.ToLowerInvariant(), hash));
            Require(!UpdateSourceParser.VerifySha256(new string('B', 64), hash));

            var manifest = UpdateSourceParser.ParseCustomManifestJson("""{"version":"2.5.0","downloadUrl":"https://dl/ns.zip","sha256":"abc","notes":"ok"}""");
            Require(manifest is { Version: "2.5.0", DownloadUrl: "https://dl/ns.zip", Sha256: "abc" });

            var newest = UpdateSourceParser.FindNewestLocalPackage([@"C:\NetSwitch-2.2.0-win-x64.zip", @"C:\NetSwitch-2.4.1-win-x64.zip"], "2.3.0");
            Require(newest is { Version: "2.4.1", IsLocalFile: true });
        });
        yield return ("Localization covers Persian keys, formatting, and English fallback", () =>
        {
            var prev = Strings.CurrentLanguage;
            try
            {
                Strings.CurrentLanguage = "فارسی";
                Require(Strings.IsPersian);
                Require(Strings.T("Settings") == "تنظیمات");
                Require(Strings.T("Download Manager") == "مدیریت دانلود");
                Require(Strings.T("DISCONNECT SOUND & VOLUME") == "صدای قطع اتصال و تنظیم ولوم");
                Require(Strings.T("POPUP POSITION & SIZE") == "موقعیت و اندازه پاپ‌آپ‌ها (بدون تغییر فوکوس)");
                Require(Strings.F("Switched to {0}", "Wi-Fi") == "سوییچ به Wi-Fi");
                Require(Strings.F("Undo ({0}s)", 8) == "بازگشت (8ث)");
                Require(Strings.T("UntranslatedKeyXYZ") == "UntranslatedKeyXYZ");

                Strings.CurrentLanguage = "English";
                Require(!Strings.IsPersian);
                Require(Strings.T("Settings") == "Settings");
                Require(Strings.F("Switched to {0}", "Wi-Fi") == "Switched to Wi-Fi");
            }
            finally
            {
                Strings.CurrentLanguage = prev;
            }
        });
        yield return ("Settings v2.2 sound and popup properties have safe defaults and DeepCopy cleanly", () =>
        {
            var original = new Settings
            {
                DisconnectSound = "RadarPing",
                DisconnectSoundPath = @"C:\sounds\alert.wav",
                SoundVolumePercent = 85,
                PopupPosition = "TopLeft",
                PopupSize = "Large",
                PopupScalePercent = 125,
                PopupCustomX = 120,
                PopupCustomY = 80
            };
            var copy = original.DeepCopy();
            Require(copy.DisconnectSound == "RadarPing" && copy.DisconnectSoundPath == @"C:\sounds\alert.wav");
            Require(copy.SoundVolumePercent == 85 && copy.PopupPosition == "TopLeft");
            Require(copy.PopupSize == "Large" && copy.PopupScalePercent == 125);
            Require(copy.PopupCustomX == 120 && copy.PopupCustomY == 80);
            var def = new Settings();
            Require(def.DisconnectSound == "SoftChime" && def.SoundVolumePercent == 70);
            Require(def.PopupPosition == "BottomRight" && def.PopupSize == "Medium" && def.PopupScalePercent == 100);
        });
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
        yield return ("SwitchPolicy.ChooseWithReason reports accurate failover reasons", () =>
        {
            var policy = new SwitchPolicy();
            var settings = new Settings();
            var now = DateTimeOffset.UtcNow;
            var offline = policy.ChooseWithReason(settings, [new("a", null, 0, 2, 0, 4), new("b", 90, 4, 0, 0, 4)], "a", now, now);
            Require(offline.TargetId == "b" && offline.Reason.Contains("Offline", StringComparison.OrdinalIgnoreCase));
            var poor = policy.ChooseWithReason(settings, [new("a", 65, 0, 0, 3, 4), new("b", 85, 4, 0, 0, 4)], "a", now, null);
            Require(poor.TargetId == "b" && poor.Reason.Contains("Poor", StringComparison.OrdinalIgnoreCase));
            var smart = policy.ChooseWithReason(settings, [new("a", 60, 4, 0, 0, 4), new("b", 82, 4, 0, 0, 4)], "a", now, null);
            Require(smart.TargetId == "b" && smart.Reason.Contains("+22", StringComparison.Ordinal));
            var priority = policy.ChooseWithReason(settings with { Mode = Mode.Priority }, [new("a", 75, 4, 0, 0, 4), new("b", 90, 4, 0, 0, 4)], "b", now, null);
            Require(priority.TargetId == "a" && priority.Reason.Contains("Priority", StringComparison.OrdinalIgnoreCase));
            var initial = policy.ChooseWithReason(settings, [new("a", 85, 4, 0, 0, 4)], null, now, null);
            Require(initial.TargetId == "a" && initial.Reason.Contains("Initial", StringComparison.OrdinalIgnoreCase));
        });
        yield return ("Settings.DeepCopy isolates nested collection mutations", () =>
        {
            var original = new Settings { Priority = ["a", "b"] };
            original.Adapters["a"] = new("Home", false, false);
            var copy = original.DeepCopy();
            copy.Priority.Add("c");
            copy.Adapters["a"] = new("Office", true, true);
            copy.Targets.Clear();
            Require(original.Priority.Count == 2 && original.Adapters["a"].Alias == "Home" && original.Targets.Count == 3);
        });
        yield return ("DiagnosticsAnalyzer detects flapping, tight timeouts, shared gateways, and overlay states", () =>
        {
            var now = DateTimeOffset.UtcNow;
            var settings = new Settings { TimeoutMs = 2200, FlClashCompatibility = true };
            var probeTimedOut = new ProbeEndpointSnapshot("https://github.com/robots.txt", "140.82.114.4", 2, true, false, 140, "Timed out after 2200 ms");
            var qOk = new Quality(new("a", 90, 4, 0, 0, 4), Health.Excellent, 140, 0, 3, 15, false, true, true, false);
            var adapters = new[]
            {
                new AdapterDiagnosticInput("a", "Network", "Ethernet 3", "USB tethering", true, true, false, false, true, ["192.168.0.1"], qOk, [probeTimedOut]),
                new AdapterDiagnosticInput("b", "Mirax", "Wi-Fi", "Wi-Fi", true, true, false, false, false, ["192.168.0.1"], qOk, [])
            };
            var events = Enumerable.Range(0, 5).Select(i => new SwitchRecord(now.AddMinutes(-i), "Network", "Switched — Offline failover")).ToArray();
            var findings = DiagnosticsAnalyzer.Analyze(new(settings, adapters, "a", true, true, "Proxy/TUN overlay active", true, events, now));
            Require(findings.Any(f => f.Severity == DiagnosticSeverity.Critical && f.Title.Contains("recovery", StringComparison.OrdinalIgnoreCase)));
            Require(findings.Any(f => f.Severity == DiagnosticSeverity.Warning && f.Title.Contains("Rapid switching", StringComparison.OrdinalIgnoreCase)));
            Require(findings.Any(f => f.Severity == DiagnosticSeverity.Warning && f.Title.Contains("timeout", StringComparison.OrdinalIgnoreCase)));
            Require(findings.Any(f => f.Severity == DiagnosticSeverity.Warning && f.Title.Contains("Shared IPv4 gateway", StringComparison.OrdinalIgnoreCase)));
            Require(findings.Any(f => f.Severity == DiagnosticSeverity.Info && f.Title.Contains("Link-local-only IPv6", StringComparison.OrdinalIgnoreCase)));
            Require(findings.Any(f => f.Severity == DiagnosticSeverity.Info && f.Title.Contains("UDP DNS", StringComparison.OrdinalIgnoreCase)));
            Require(findings.Any(f => f.Severity == DiagnosticSeverity.Info && f.Title.Contains("Proxy/TUN overlay managed", StringComparison.OrdinalIgnoreCase)));

            var allDownQ = new Quality(new("a", null, 0, 2, 0, 0), Health.Offline, null, 100, null, null, false, false, false, false);
            var downFindings = DiagnosticsAnalyzer.Analyze(new(settings with { FlClashCompatibility = false },
                [adapters[0] with { Quality = allDownQ }], "a", true, false, "Overlay active", false, [], now));
            Require(downFindings.Any(f => f.Severity == DiagnosticSeverity.Critical && f.Title.Contains("unreachable", StringComparison.OrdinalIgnoreCase)));
            Require(downFindings.Any(f => f.Severity == DiagnosticSeverity.Warning && f.Title.Contains("Unmanaged VPN", StringComparison.OrdinalIgnoreCase)));
        });
        yield return ("RouteTransaction tolerates duplicate route keys safely", () => WithFolder(path =>
        {
            var store = new DuplicateRouteStore();
            new RouteTransaction(store, path).Switch("b", ["a", "b"], [2], () => true);
            new RouteTransaction(store, path).Restore();
            Require(!File.Exists(path));
        }));
        yield return ("SettingsPresets produce distinct profiles while preserving user adapters and targets", () =>
        {
            var baseSettings = new Settings { Mode = Mode.Priority, Priority = ["a", "b"] };
            baseSettings.Adapters["a"] = new("Home", false, true);
            var balanced = SettingsPresets.Balanced(baseSettings);
            var fast = SettingsPresets.FastFailover(baseSettings);
            var stable = SettingsPresets.UltraStable(baseSettings);
            var lowData = SettingsPresets.LowData(baseSettings);
            Require(balanced.TimeoutMs == 3500 && fast.IntervalSeconds == 3 && stable.CooldownSeconds == 60 && !lowData.SpeedEnabled);
            Require(fast.Adapters["a"].Alias == "Home" && stable.Mode == Mode.Priority && lowData.Targets.Count == 3);
        });
        yield return ("DiagnosticsAnalyzer.SuggestTuning proposes safe fixes only when issues exist", () =>
        {
            var now = DateTimeOffset.UtcNow;
            var probeTimedOut = new ProbeEndpointSnapshot("https://github.com/robots.txt", "140.82.114.4", 2, true, false, 140, "Timed out after 2200 ms");
            var qOk = new Quality(new("a", 90, 4, 0, 0, 4), Health.Excellent, 140, 0, 3, 15, true, true, true, false);
            var adapters = new[] { new AdapterDiagnosticInput("a", "Net", "Ethernet", "Ethernet", true, true, false, false, false, ["192.168.1.1"], qOk, [probeTimedOut]) };
            var tuned = DiagnosticsAnalyzer.SuggestTuning(new(new Settings { TimeoutMs = 2200, FlClashCompatibility = false },
                adapters, "a", true, false, "Overlay", false, [], now), out var summary);
            Require(tuned is not null && tuned.TimeoutMs >= 3500 && tuned.FlClashCompatibility && summary.Length > 0);

            var clean = DiagnosticsAnalyzer.SuggestTuning(new(new Settings(),
                [adapters[0] with { Probes = [] }], "a", false, false, "OK", false, [], now), out _);
            Require(clean is null);
        });
        yield return ("TrafficTracker calculates rates, accumulates session totals, and handles counter resets", () =>
        {
            var tracker = new TrafficTracker();
            var t0 = DateTimeOffset.UtcNow;
            var s0 = tracker.Update("a", 1_000_000, 500_000, t0);
            Require(s0.RxBytesPerSec == 0 && s0.SessionTotalBytes == 0);

            var s1 = tracker.Update("a", 3_000_000, 1_000_000, t0.AddSeconds(2));
            Require(Math.Abs(s1.RxBytesPerSec - 1_000_000) < 1 && Math.Abs(s1.TxBytesPerSec - 250_000) < 1);
            Require(s1.SessionRxBytes == 2_000_000 && s1.SessionTxBytes == 500_000 && s1.SessionTotalBytes == 2_500_000);

            // Simulate OS counter reset after adapter reconnect (new counters smaller than previous)
            var s2 = tracker.Update("a", 100, 50, t0.AddSeconds(4));
            Require(s2.RxBytesPerSec == 0 && s2.TxBytesPerSec == 0 && s2.SessionTotalBytes == 2_500_000);
        });
        yield return ("TrafficFormat formats byte rates and volumes across units", () =>
        {
            Require(TrafficFormat.Rate(0) == "0 B/s");
            Require(TrafficFormat.Rate(512) == "512 B/s");
            Require(TrafficFormat.Rate(2048) == "2 KB/s");
            Require(TrafficFormat.Rate(2.5 * 1024 * 1024).Contains("MB/s", StringComparison.Ordinal));
            Require(TrafficFormat.Volume(0) == "0 KB");
            Require(TrafficFormat.Volume(512 * 1024).Contains("KB", StringComparison.Ordinal));
            Require(TrafficFormat.Volume(50L * 1024 * 1024).Contains("MB", StringComparison.Ordinal));
            Require(TrafficFormat.Volume(2L * 1024 * 1024 * 1024).Contains("GB", StringComparison.Ordinal));
        });
        yield return ("DataCapEvaluator classifies unlimited, normal, warning, and exceeded states", () =>
        {
            Require(DataCapEvaluator.Evaluate(500L * 1024 * 1024, null).State == DataCapState.Unlimited);
            Require(DataCapEvaluator.Evaluate(50L * 1024 * 1024, 100).State == DataCapState.Normal);
            var warn = DataCapEvaluator.Evaluate(85L * 1024 * 1024, 100);
            Require(warn.State == DataCapState.Warning && warn.PercentUsed >= 85);
            var over = DataCapEvaluator.Evaluate(120L * 1024 * 1024, 100);
            Require(over.State == DataCapState.Exceeded && over.PercentUsed >= 120);
        });
        yield return ("TraceParser extracts IP, country, and edge colo safely", () =>
        {
            var parsed = TraceParser.Parse("fl=29f12\nh=www.cloudflare.com\nip=198.51.100.42\nloc=DE\ncolo=FRA\n");
            Require(parsed is { Ip: "198.51.100.42", Country: "DE", Colo: "FRA" });
            Require(TraceParser.Parse("") is null);
            Require(TraceParser.Parse("no-ip-field=true") is null);
        });
        yield return ("CsvExport formats and escapes switch history per RFC-4180", () =>
        {
            var now = new DateTimeOffset(2026, 12, 17, 10, 30, 0, TimeSpan.Zero);
            var csv = CsvExport.FormatSwitchHistory([new SwitchRecord(now, "Home, \"Fiber\"", "Switched — Higher score (+18)")]);
            Require(csv.StartsWith("Timestamp,Connection,Outcome", StringComparison.Ordinal));
            Require(csv.Contains("\"Home, \"\"Fiber\"\"\"", StringComparison.Ordinal));
            Require(csv.Contains("Switched — Higher score (+18)", StringComparison.Ordinal));
        });
        yield return ("SwitchPolicy.ChooseNextBest selects highest-scoring healthy alternative", () =>
        {
            var policy = new SwitchPolicy();
            var states = new[]
            {
                new NetworkState("a", 95, 6, 0, 0, 6),
                new NetworkState("b", 72, 4, 0, 0, 4),
                new NetworkState("c", 88, 5, 0, 0, 5),
                new NetworkState("d", 99, 0, 2, 0, 2) // failing — must be ignored
            };
            Require(policy.ChooseNextBest(states, "a") == "c");
            Require(policy.ChooseNextBest([states[0], states[3]], "a") is null);
        });
        yield return ("UsageHistoryStore tracks daily, 7d, 30d, and all-time per-adapter usage", () =>
        {
            var store = new UsageHistoryStore();
            var now = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
            store.Record("a", "Fiber", 1000, 500, now);
            store.Record("a", "Fiber", 2000, 1000, now.AddDays(-5));
            store.Record("a", "Fiber", 4000, 1000, now.AddDays(-20));
            store.Record("a", "Fiber", 8000, 2000, now.AddDays(-45));
            Require(store.TotalBytes("a", UsageRange.Today, now) == 1500);
            Require(store.TotalBytes("a", UsageRange.Days7, now) == 4500);
            Require(store.TotalBytes("a", UsageRange.Days30, now) == 9500);
            Require(store.TotalBytes("a", UsageRange.AllTime, now) == 19500);
        });
        yield return ("AppUsageStore filters by time range and specific network or all networks", () =>
        {
            var store = new AppUsageStore();
            var now = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
            store.Record("eth", "Fiber", "chrome", 8000, 2000, now);
            store.Record("wifi", "Wi-Fi", "chrome", 4000, 1000, now.AddDays(-3));
            store.Record("wifi", "Wi-Fi", "steam", 15000, 5000, now);
            var allToday = store.Query(UsageRange.Today, null, now);
            Require(allToday.Length == 2 && allToday[0].AppName == "steam" && allToday[0].TotalBytes == 20000);
            var ethOnly = store.Query(UsageRange.Days7, "eth", now);
            Require(ethOnly.Length == 1 && ethOnly[0].AppName == "chrome" && ethOnly[0].TotalBytes == 10000 && Math.Abs(ethOnly[0].SharePercent - 100) < 0.1);
            var all7d = store.Query(UsageRange.Days7, null, now);
            Require(all7d.First(r => r.AppName == "chrome").NetworkCount == 2);
        });
        yield return ("SpikeDetector triggers above threshold and enforces per-app cooldown", () =>
        {
            var detector = new SpikeDetector();
            var now = DateTimeOffset.UtcNow;
            var high = new Dictionary<string, (long, long)> { ["steam"] = (35L * 1024 * 1024, 0) };
            var alert1 = detector.Evaluate("Wi-Fi", high, 5.0, 5.0, now);
            Require(alert1 is { AppName: "steam" } && alert1.MbPerSec >= 6.9);
            Require(detector.Evaluate("Wi-Fi", high, 5.0, 5.0, now.AddSeconds(20)) is null);
            Require(detector.Evaluate("Wi-Fi", high, 5.0, 5.0, now.AddSeconds(65)) is not null);
        });
        yield return ("UptimeTracker computes 24h uptime percentage and outage transitions", () =>
        {
            var tracker = new UptimeTracker();
            var start = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
            tracker.Record("a", Health.Excellent, true, start);
            tracker.Record("a", Health.Good, true, start.AddMinutes(5));
            tracker.Record("a", Health.Offline, false, start.AddMinutes(10));
            tracker.Record("a", Health.Excellent, true, start.AddMinutes(15));
            var summary = tracker.Summarize("a", start.AddMinutes(15));
            Require(summary.TotalSamples == 4 && summary.OutageCount == 1 && Math.Abs(summary.UptimePercent - 75.0) < 0.1);
            Require(summary.Timeline.Length == 48);
        });
        yield return ("BufferbloatGrader assigns accurate A+ through F grades", () =>
        {
            Require(BufferbloatGrader.Evaluate(20, 23).Grade == "A+");
            Require(BufferbloatGrader.Evaluate(20, 35).Grade == "A");
            Require(BufferbloatGrader.Evaluate(20, 55).Grade == "B");
            Require(BufferbloatGrader.Evaluate(20, 95).Grade == "C");
            Require(BufferbloatGrader.Evaluate(20, 180).Grade == "D");
            Require(BufferbloatGrader.Evaluate(20, 320).Grade == "F");
        });
        yield return ("DnsCatalog provides categorized presets and ranks reachable servers fastest first", () =>
        {
            Require(DnsCatalog.Presets.Count >= 8 && DnsCatalog.Find("cloudflare")?.PrimaryV4 == "1.1.1.1");
            var ranked = DnsCatalog.Rank([
                new(DnsCatalog.Presets[0], false, null, null, 0, 2),
                new(DnsCatalog.Presets[1], true, 42.0, 40.0, 2, 2),
                new(DnsCatalog.Presets[2], true, 18.5, 17.0, 2, 2)
            ]);
            Require(ranked[0].Preset.Id == DnsCatalog.Presets[2].Id && !ranked[2].Reachable);
        });
        yield return ("LocationProfileMatcher matches enabled SSID or gateway rules case-insensitively", () =>
        {
            var profiles = new[]
            {
                new LocationProfile("Disabled", "Office", "LowData", null, false),
                new LocationProfile("Home", "192.168.1.1", "Balanced", null, true),
                new LocationProfile("Travel", "iPhone", "LowData", 500, true)
            };
            Require(LocationProfileMatcher.Match(profiles, "Office", "10.0.0.1") is null);
            Require(LocationProfileMatcher.Match(profiles, "MyWiFi", "192.168.1.1")?.Name == "Home");
            Require(LocationProfileMatcher.Match(profiles, "Mirax iPhone 15", "172.20.10.1")?.Name == "Travel");
        });
        yield return ("HtmlReportBuilder generates safe encoded HTML report", () =>
        {
            var html = HtmlReportBuilder.Build(new ReportData(
                DateTimeOffset.UtcNow, "2.0.0", "Office <Fiber>", "SmartAuto",
                [new("Office <Fiber>", "Ethernet", "Excellent", 95, 22.4, 0, 50.0, 99.5, 1024 * 1024 * 120)],
                [],
                [new("chrome", 1024 * 1024 * 80, 1024 * 1024 * 10, 1024 * 1024 * 90, 75, 1)],
                [],
                [new(DateTimeOffset.UtcNow, "Office <Fiber>", "Switched")]));
            Require(html.Contains("<!DOCTYPE html>") && html.Contains("Office &lt;Fiber&gt;") && !html.Contains("Office <Fiber>"));
        });
        yield return ("Strings localization translates Persian keys and falls back to English", () =>
        {
            Require(Strings.T("Settings", "فارسی") == "تنظیمات");
            Require(Strings.T("Settings", "English") == "Settings");
            Require(Strings.T("UnmappedKey", "فارسی") == "UnmappedKey");
        });
        yield return ("Settings v2.0 defaults enable new features and DeepCopy isolates new lists", () =>
        {
            var s = new Settings();
            Require(s.GatewayCheckEnabled && s.CaptivePortalCheckEnabled && s.ProxyHealthCheckEnabled &&
                    s.SwitchUndoToastEnabled && s.AppUsageTrackingEnabled && s.UptimeHistoryEnabled &&
                    s.LocationProfilesEnabled && s.SoundAlertsEnabled && s.TrayIconStyle == "BrandBadge");
            var copy = s.DeepCopy() with { TrayIconStyle = "StatusColor" };
            copy.CustomWatchlist.Add(new("Test", "9.9.9.9", 443));
            copy.LocationProfiles.Add(new("Office", "10.0.0.1", "Balanced"));
            Require(copy.CustomWatchlist.Count == s.CustomWatchlist.Count + 1 && s.LocationProfiles.Count == 0 && copy.TrayIconStyle == "StatusColor");
            Require(s.MultiWanDownloaderEnabled && s.DownloadSuggestionEnabled && s.DownloadStreamsPerAdapter == 4);
        });
        yield return ("DownloadPlanner splits files across multi-WAN blocks and handles non-splittable", () =>
        {
            var single = DownloadPlanner.PlanBlocks(10_000_000, splittable: false, networkCount: 3);
            Require(single.Length == 1 && single[0].RangeStart == 0 && single[0].RangeEnd == 9_999_999);
            var multi = DownloadPlanner.PlanBlocks(40L * 1024 * 1024, splittable: true, networkCount: 2, streamsPerNetwork: 4);
            Require(multi.Length >= 8 && multi[0].RangeStart == 0 && multi[^1].RangeEnd == 40L * 1024 * 1024 - 1);
            for (var i = 1; i < multi.Length; i++)
                Require(multi[i].RangeStart == multi[i - 1].RangeEnd!.Value + 1);
        });
        yield return ("DownloadPlanner.NextBlock avoids failing adapters and races slow tail blocks", () =>
        {
            var blocks = DownloadPlanner.PlanBlocks(3L * 1024 * 1024, splittable: true, networkCount: 2, streamsPerNetwork: 1);
            var avoid = new Dictionary<int, string> { [0] = "nicA" };
            var pick1 = DownloadPlanner.NextBlock(blocks, "nicA", avoid);
            Require(pick1 is { IsTailRace: false } && pick1.Value.Block.Index == 1);
            // Mark all blocks downloading on nicB except completed ones; nicA should tail-race the one with most remaining bytes
            blocks[0].Status = BlockStatus.Completed;
            blocks[1].Status = BlockStatus.Downloading; blocks[1].OwnerAdapterId = "nicB"; blocks[1].BytesDownloaded = 900_000;
            blocks[2].Status = BlockStatus.Downloading; blocks[2].OwnerAdapterId = "nicB"; blocks[2].BytesDownloaded = 100_000;
            var race = DownloadPlanner.NextBlock(blocks, "nicA", new Dictionary<int, string>(), allowTailRace: true);
            Require(race is { IsTailRace: true } && race.Value.Block.Index == 2);
        });
        yield return ("DownloadUrlClassifier detects downloadable files, ignores web pages and excluded domains", () =>
        {
            var zip = DownloadUrlClassifier.Analyze("https://cdn.example.com/files/archive-v2.zip");
            Require(zip is { FileName: "archive-v2.zip", Category: DownloadCategory.Compressed });
            var gh = DownloadUrlClassifier.Analyze("https://github.com/org/repo/releases/download/v1.0/app-setup.exe");
            Require(gh is { Category: DownloadCategory.Programs });
            Require(DownloadUrlClassifier.Analyze("https://example.com/blog/article") is null);
            Require(DownloadUrlClassifier.Analyze("https://cdn.example.com/files/archive-v2.zip", "example.com") is null);
        });
        yield return ("DownloadFileNaming parses RFC-5987 Content-Disposition and avoids filename collisions", () =>
        {
            Require(DownloadFileNaming.ParseContentDisposition("attachment; filename*=UTF-8''my%20file.iso") == "my file.iso");
            Require(DownloadFileNaming.ParseContentDisposition("attachment; filename=\"installer.msi\"") == "installer.msi");
            Require(DownloadFileNaming.Categorize("ubuntu-24.04.iso") == DownloadCategory.DiskImages);
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Downloads\a.zip", @"C:\Downloads\a (1).zip" };
            Require(DownloadFileNaming.UniquePath(@"C:\Downloads", "a.zip", existing.Contains) == @"C:\Downloads\a (2).zip");
        });
        yield return ("UpdateSourceParser supports Google Drive share links, confirm forms, BOM JSON, and default manifest", () =>
        {
            Require(UpdateSourceParser.ResolveEffectiveSource("") == UpdateSourceParser.DefaultUpdateSourceUrl);
            Require(UpdateSourceParser.ResolveEffectiveSource("  ") == UpdateSourceParser.DefaultUpdateSourceUrl);
            Require(UpdateSourceParser.TryExtractGoogleDriveFileId("https://drive.google.com/file/d/1kzSK30Ty5ATLH7qwJUFugQstRp4PHqQ0/view?usp=sharing", out var id1) && id1 == "1kzSK30Ty5ATLH7qwJUFugQstRp4PHqQ0");
            Require(UpdateSourceParser.TryExtractGoogleDriveFileId("https://drive.google.com/open?id=1ZQqI_LxjuJwaYAlyf1PHuZuI_WaOLH7N", out var id2) && id2 == "1ZQqI_LxjuJwaYAlyf1PHuZuI_WaOLH7N");
            Require(UpdateSourceParser.NormalizeDownloadUrl("https://drive.google.com/file/d/1kzSK30Ty5ATLH7qwJUFugQstRp4PHqQ0/view") == "https://drive.usercontent.google.com/download?id=1kzSK30Ty5ATLH7qwJUFugQstRp4PHqQ0&export=download&confirm=t");
            var (kind, endpoint) = UpdateSourceParser.NormalizeEndpoint("https://drive.google.com/file/d/1kzSK30Ty5ATLH7qwJUFugQstRp4PHqQ0/view");
            Require(kind == "CustomManifest" && endpoint.Contains("drive.usercontent.google.com/download?id=1kzSK30Ty5ATLH7qwJUFugQstRp4PHqQ0", StringComparison.Ordinal));
            var bomJson = "\uFEFF{\"version\":\"2.3.1\",\"downloadUrl\":\"https://drive.google.com/file/d/abc123456789/view\",\"fileName\":\"NetSwitch-2.3.1-win-x64.zip\",\"sha256\":\"deadbeef\"}";
            var parsed = UpdateSourceParser.ParseCustomManifestJson(bomJson);
            Require(parsed is { Version: "2.3.1", Sha256: "deadbeef" });
            var html = "<form id=\"download-form\" action=\"https://drive.usercontent.google.com/download\" method=\"get\"><input type=\"hidden\" name=\"id\" value=\"FILE123\"><input type=\"hidden\" name=\"export\" value=\"download\"><input type=\"hidden\" name=\"confirm\" value=\"t\"><input type=\"hidden\" name=\"uuid\" value=\"u-999\"></form>";
            var confirmUrl = UpdateSourceParser.TryExtractDriveConfirmUrl(html, new Uri("https://drive.google.com/uc?id=FILE123"));
            Require(confirmUrl is not null && confirmUrl.Contains("id=FILE123", StringComparison.Ordinal) && confirmUrl.Contains("uuid=u-999", StringComparison.Ordinal));
            var def = new Settings();
            Require(def.AutoInstallUpdatesEnabled && def.UpdateSourceUrl == UpdateSourceParser.DefaultUpdateSourceUrl);
            var copy = def.DeepCopy();
            Require(copy.AutoInstallUpdatesEnabled == def.AutoInstallUpdatesEnabled);
            var c1 = UpdateSourceParser.ResolveCandidateSources("");
            Require(c1.Count == 2 && c1[0] == UpdateSourceParser.DefaultUpdateSourceUrl && c1[1] == UpdateSourceParser.DefaultGitHubRepo);
            var c2 = UpdateSourceParser.ResolveCandidateSources("Mirax226/NetSwitch");
            Require(c2.Count == 2 && c2[0] == "Mirax226/NetSwitch" && c2[1] == UpdateSourceParser.DefaultUpdateSourceUrl);
            var c3 = UpdateSourceParser.ResolveCandidateSources("https://example.com/manifest.json");
            Require(c3.Count == 1 && c3[0] == "https://example.com/manifest.json");
        });
        yield return ("Restore recovers offline interface metrics via ReadInterface when default route disappears", () => WithFolder(path =>
        {
            var table = new RouteMemory([
                new(new("eth", 2, "192.168.1.1"), 0, 25, true),
                new(new("wifi", 2, "192.168.0.1"), 0, 35, true)
            ]);
            new RouteTransaction(table, path).Switch("eth", ["eth", "wifi"], [2], () => table.InterfaceWinner(2) == "eth");
            // Simulate Wi-Fi going offline: its default route disappears, but its Windows interface still exists
            table.DropRoutesKeepInterface("wifi");
            var tx = new RouteTransaction(table, path);
            tx.Restore();
            Require(!tx.RecoveryPending);
            var wifiIf = table.ReadInterface(new("wifi", 2));
            Require(wifiIf is { Automatic: true });
            Require(table.Read().Single(r => r.Key.AdapterId == "eth").AutomaticMetric);
        }));
        yield return ("Restore clears journal cleanly when an unplugged USB adapter disappears completely", () => WithFolder(path =>
        {
            var table = new RouteMemory([
                new(new("eth", 2, "192.168.1.1"), 0, 25, true),
                new(new("usb", 2, "10.0.0.1"), 0, 15, true)
            ]);
            new RouteTransaction(table, path).Switch("eth", ["eth", "usb"], [2], () => table.InterfaceWinner(2) == "eth");
            // Simulate USB phone physically unplugged (both route and interface gone)
            table.RemoveAdapter("usb");
            var tx = new RouteTransaction(table, path);
            tx.Restore();
            Require(!tx.RecoveryPending);
            Require(table.Read().Single(r => r.Key.AdapterId == "eth").AutomaticMetric);
        }));
        yield return ("RestoreBestEffort restores unchanged metrics, preserves external metrics, and clears journal", () => WithFolder(path =>
        {
            var table = Sample();
            var rowA = table.Read().First(item => item.Key.AdapterId == "a" && item.Key.Family == 2);
            var rowB = table.Read().First(item => item.Key.AdapterId == "b" && item.Key.Family == 2);
            Switch(table, path, "b");
            // Simulate an external tool changing 'b' route metric (which is in the journal) to 300
            table.Set("b", 2, 300);
            var tx = new RouteTransaction(table, path);
            Reject<InvalidOperationException>(tx.Restore);
            Require(tx.RecoveryPending);
            var summary = tx.RestoreBestEffort();
            Require(!tx.RecoveryPending);
            Require(summary.SkippedExternal >= 1);
            Require(table.Read().Single(item => item.Key == rowB.Key).Metric == 300);
            Require(table.Read().Single(item => item.Key == rowA.Key).InterfaceMetric == rowA.InterfaceMetric);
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
        private readonly Dictionary<InterfaceKey, InterfaceMetricState> offlineInterfaces = [];
        internal int Writes { get; private set; }
        internal int FailOnWrite { get; set; }
        public IReadOnlyList<DefaultRoute> Read() => routes.Values.ToArray();
        public InterfaceMetricState? ReadInterface(InterfaceKey key)
        {
            var sample = routes.Values.FirstOrDefault(r => r.Key.AdapterId == key.AdapterId && r.Key.Family == key.Family);
            if (sample is not null) return new InterfaceMetricState(sample.InterfaceMetric, sample.AutomaticMetric);
            return offlineInterfaces.TryGetValue(key, out var state) ? state : null;
        }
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
            if (keys.Length == 0)
            {
                if (!offlineInterfaces.TryGetValue(change.Key, out var cur)) throw new InvalidOperationException("Missing interface");
                var matchesOff = change.Before.Automatic ? cur.Automatic : !cur.Automatic && cur.Metric == change.Before.Metric;
                if (!matchesOff) throw new InvalidOperationException("Concurrent interface metric change");
                offlineInterfaces[change.Key] = change.After;
                return;
            }
            foreach (var key in keys)
            {
                var route = routes[key];
                var matches = change.Before.Automatic ? route.AutomaticMetric : !route.AutomaticMetric && route.InterfaceMetric == change.Before.Metric;
                if (!matches) throw new InvalidOperationException("Concurrent interface metric change");
                var newMetric = change.After.Automatic ? change.After.Metric : change.After.Metric;
                routes[key] = route with { InterfaceMetric = newMetric, AutomaticMetric = change.After.Automatic };
            }
        }
        internal void DropRoutesKeepInterface(string adapterId)
        {
            foreach (var route in routes.Values.Where(r => r.Key.AdapterId == adapterId).ToArray())
            {
                offlineInterfaces[new InterfaceKey(route.Key.AdapterId, route.Key.Family)] =
                    new InterfaceMetricState(route.InterfaceMetric, route.AutomaticMetric);
                routes.Remove(route.Key);
            }
        }
        internal void RemoveAdapter(string adapterId)
        {
            foreach (var key in routes.Keys.Where(k => k.AdapterId == adapterId).ToArray())
                routes.Remove(key);
            foreach (var key in offlineInterfaces.Keys.Where(k => k.AdapterId == adapterId).ToArray())
                offlineInterfaces.Remove(key);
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

    private sealed class DuplicateRouteStore : IRouteStore
    {
        private readonly List<DefaultRoute> rows =
        [
            new(new("a", 2, "10.1.0.1"), 5, 15),
            new(new("a", 2, "10.1.0.1"), 25, 15),
            new(new("b", 2, "10.2.0.1"), 50, 20)
        ];
        public IReadOnlyList<DefaultRoute> Read() => rows.ToArray();
        public void Replace(RouteChange change)
        {
            var index = rows.FindIndex(r => r.Key == change.Key && r.Metric == change.Before);
            if (index < 0) throw new InvalidOperationException("Missing route");
            rows[index] = rows[index] with { Metric = change.After };
        }
        public void ReplaceInterface(InterfaceChange change)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Key.AdapterId == change.Key.AdapterId && rows[i].Key.Family == change.Key.Family)
                    rows[i] = rows[i] with { InterfaceMetric = change.After.Metric, AutomaticMetric = change.After.Automatic };
            }
        }
    }
}
