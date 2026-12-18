namespace NetSwitch.Core;

public sealed record RouteKey(string AdapterId, int Family, string Gateway);
public sealed record InterfaceKey(string AdapterId, int Family);
public sealed record InterfaceMetricState(uint Metric, bool Automatic);
public sealed record DefaultRoute(RouteKey Key, uint Metric, uint InterfaceMetric, bool AutomaticMetric = false);
public sealed record RouteChange(RouteKey Key, uint Before, uint After);
public sealed record InterfaceChange(InterfaceKey Key, InterfaceMetricState Before, InterfaceMetricState After);
public sealed record RouteJournal(
    List<RouteChange> Original,
    List<RouteChange>? Pending,
    List<InterfaceChange>? OriginalInterfaces = null,
    List<InterfaceChange>? PendingInterfaces = null);

public sealed record RestoreResult(int RestoredRoutes, int RestoredInterfaces, int SkippedMissing, int SkippedExternal);

public interface IRouteStore
{
    IReadOnlyList<DefaultRoute> Read();
    InterfaceMetricState? ReadInterface(InterfaceKey key) => null;
    void Replace(RouteChange change);
    void ReplaceInterface(InterfaceChange change);
}

public sealed class RouteTransaction(IRouteStore store, string path)
{
    private const uint PreferredInterfaceMetric = 5;
    private const uint CompetitorInterfaceGap = 50;

    public bool RecoveryPending => File.Exists(path);

    public void Switch(string target, HashSet<string> managed, HashSet<int> usableFamilies, Func<bool> verify)
    {
        var existing = JsonFile.Read<RouteJournal>(path) ?? new([], null, [], null);
        if (existing.Pending is not null || existing.PendingInterfaces is not null)
            throw new InvalidOperationException("Resolve the interrupted switch first.");
        var existingInterfaces = existing.OriginalInterfaces ?? [];
        var routes = store.Read();
        var changes = new List<RouteChange>();
        var interfaceChanges = new List<InterfaceChange>();
        var seenInterfaces = new HashSet<InterfaceKey>();

        foreach (var family in usableFamilies)
        {
            var defaults = routes.Where(route => route.Key.Family == family).ToArray();
            var preferred = defaults.Where(route => route.Key.AdapterId == target).MinBy(Effective);
            if (preferred is null) continue;
            var competing = defaults.Where(route => route.Key.AdapterId != target).ToArray();
            var bestManaged = defaults.Where(route => managed.Contains(route.Key.AdapterId)).MinBy(Effective);
            if (bestManaged is null || competing.Any(route => !managed.Contains(route.Key.AdapterId) &&
                    Effective(route) <= Effective(bestManaged)))
                throw new InvalidOperationException("An unmanaged default route has precedence.");

            var targetIfMetric = Math.Min(preferred.InterfaceMetric, PreferredInterfaceMetric);
            if (targetIfMetric == 0) targetIfMetric = PreferredInterfaceMetric;
            var preferredMetric = Math.Min(preferred.Metric, 1u);
            var targetEffective = (ulong)targetIfMetric + preferredMetric;

            if (competing.Any(route => !managed.Contains(route.Key.AdapterId) && Effective(route) <= targetEffective))
                throw new InvalidOperationException("An unmanaged default route has precedence.");

            var alreadyWinsEffective = competing.All(route => Effective(route) > Effective(preferred));
            var alreadyWinsInterface = competing.Where(route => managed.Contains(route.Key.AdapterId))
                .All(route => route.InterfaceMetric > preferred.InterfaceMetric);
            if (alreadyWinsEffective && alreadyWinsInterface) continue;

            AddInterface(preferred, targetIfMetric);
            AddRoute(preferred, preferredMetric);

            foreach (var route in competing.Where(route => managed.Contains(route.Key.AdapterId)))
            {
                var desiredIfMetric = Math.Max(route.InterfaceMetric, targetIfMetric + CompetitorInterfaceGap);
                var needIfChange = route.InterfaceMetric <= targetIfMetric || Effective(route) <= targetEffective;
                var effectiveIfMetric = needIfChange ? desiredIfMetric : route.InterfaceMetric;
                if (needIfChange) AddInterface(route, effectiveIfMetric);
                if ((ulong)effectiveIfMetric + route.Metric <= targetEffective)
                    AddRoute(route, checked((uint)(targetEffective + 15 - effectiveIfMetric)));
            }
        }

        if (changes.Count == 0 && interfaceChanges.Count == 0)
        {
            if (!verify()) throw new InvalidOperationException("Windows selected a different outbound interface.");
            return;
        }

        foreach (var change in changes)
        {
            var baseline = existing.Original.Find(item => item.Key == change.Key);
            if (baseline is not null && baseline.After != change.Before && baseline.Before != change.Before)
                throw new InvalidOperationException("Windows or another application changed a managed route.");
        }
        foreach (var change in interfaceChanges)
        {
            var baseline = existingInterfaces.Find(item => item.Key == change.Key);
            if (baseline is not null && !MatchesInterface(change.Before, baseline.After) &&
                !MatchesInterface(change.Before, baseline.Before) && !baseline.Before.Automatic)
                throw new InvalidOperationException($"Windows or another application changed a managed interface metric ({change.Key.AdapterId}: current={change.Before}, baseline={baseline.Before}, last={baseline.After}).");
        }

        JsonFile.Write(path, new RouteJournal(existing.Original, changes, existingInterfaces, interfaceChanges));
        try
        {
            // Demote competitors first so the intended target never loses to a newly lowered metric.
            foreach (var change in interfaceChanges.OrderByDescending(item => item.After.Metric > item.Before.Metric))
                store.ReplaceInterface(change);
            foreach (var change in changes.OrderByDescending(item => item.After > item.Before))
                store.Replace(change);

            var currentRoutes = store.Read();
            var currentMap = ToRouteMap(currentRoutes);
            if (changes.Any(change => !currentMap.TryGetValue(change.Key, out var metric) || metric != change.After))
                throw new InvalidOperationException("Windows did not confirm the updated route metric.");
            if (interfaceChanges.Any(change => !ConfirmInterface(currentRoutes, change.Key, change.After)))
                throw new InvalidOperationException("Windows did not confirm the updated interface metric.");
            if (!verify())
                throw new InvalidOperationException("The selected routes did not pass outbound verification.");

            var original = existing.Original.ToDictionary(item => item.Key);
            foreach (var change in changes)
            {
                var before = original.TryGetValue(change.Key, out var first) ? first.Before : change.Before;
                if (before == change.After) original.Remove(change.Key);
                else original[change.Key] = change with { Before = before };
            }

            var originalIf = existingInterfaces.ToDictionary(item => item.Key);
            foreach (var change in interfaceChanges)
            {
                var before = originalIf.TryGetValue(change.Key, out var first) ? first.Before : change.Before;
                if (MatchesInterface(before, change.After)) originalIf.Remove(change.Key);
                else originalIf[change.Key] = change with { Before = before };
            }

            Persist(new(original.Values.ToList(), null, originalIf.Values.ToList(), null));
        }
        catch
        {
            Revert(changes.AsEnumerable().Reverse(), interfaceChanges.AsEnumerable().Reverse(), allowExternalConflicts: false);
            Persist(new(existing.Original, null, existingInterfaces, null));
            throw;
        }

        void AddRoute(DefaultRoute route, uint metric)
        {
            if (route.Metric != metric) changes.Add(new(route.Key, route.Metric, metric));
        }

        void AddInterface(DefaultRoute route, uint metric)
        {
            var key = new InterfaceKey(route.Key.AdapterId, route.Key.Family);
            if (!seenInterfaces.Add(key)) return;
            var before = new InterfaceMetricState(route.InterfaceMetric, route.AutomaticMetric);
            var after = new InterfaceMetricState(metric, false);
            if (before != after) interfaceChanges.Add(new(key, before, after));
        }
    }

    public void Restore() => RestoreCore(allowExternalConflicts: false);

    public RestoreResult RestoreBestEffort() => RestoreCore(allowExternalConflicts: true);

    private RestoreResult RestoreCore(bool allowExternalConflicts)
    {
        var journal = JsonFile.Read<RouteJournal>(path);
        if (journal is null) return new RestoreResult(0, 0, 0, 0);
        int rr = 0, ri = 0, sm = 0, se = 0;

        if (journal.Pending is not null || journal.PendingInterfaces is not null)
        {
            var r1 = Revert((journal.Pending ?? []).AsEnumerable().Reverse(),
                (journal.PendingInterfaces ?? []).AsEnumerable().Reverse(),
                allowExternalConflicts);
            rr += r1.RestoredRoutes; ri += r1.RestoredInterfaces; sm += r1.SkippedMissing; se += r1.SkippedExternal;
            journal = journal with { Pending = null, PendingInterfaces = null };
            Persist(journal);
        }

        var r2 = Revert(journal.Original.AsEnumerable().Reverse(),
            (journal.OriginalInterfaces ?? []).AsEnumerable().Reverse(),
            allowExternalConflicts);
        rr += r2.RestoredRoutes; ri += r2.RestoredInterfaces; sm += r2.SkippedMissing; se += r2.SkippedExternal;
        File.Delete(path);
        return new RestoreResult(rr, ri, sm, se);
    }

    private RestoreResult Revert(
        IEnumerable<RouteChange> changes,
        IEnumerable<InterfaceChange> interfaceChanges,
        bool allowExternalConflicts)
    {
        var routeList = changes.ToArray();
        var ifaceList = interfaceChanges.ToArray();
        var currentRoutes = store.Read();
        var currentMap = ToRouteMap(currentRoutes);
        var attemptedRoutes = new List<RouteChange>();
        var attemptedIfaces = new List<InterfaceChange>();
        var skippedMissing = 0;
        var skippedExternal = 0;

        foreach (var change in routeList)
        {
            if (!currentMap.TryGetValue(change.Key, out var metric))
            {
                // Transient default route disappeared (Wi-Fi disconnected, USB unplugged, or DHCP gateway changed).
                skippedMissing++;
                continue;
            }
            if (metric == change.Before) continue;
            if (metric != change.After)
            {
                skippedExternal++;
                continue;
            }
            store.Replace(new(change.Key, change.After, change.Before));
            attemptedRoutes.Add(change);
        }

        foreach (var change in ifaceList)
        {
            var currentState = ReadCurrentInterfaceState(currentRoutes, change.Key);
            if (currentState is null)
            {
                // Adapter was physically unplugged/removed from Windows.
                skippedMissing++;
                continue;
            }
            if (MatchesInterface(currentState, change.Before)) continue;
            if (!MatchesInterface(currentState, change.After))
            {
                skippedExternal++;
                continue;
            }
            store.ReplaceInterface(new(change.Key, currentState, change.Before));
            attemptedIfaces.Add(change);
        }

        var restoredRoutes = store.Read();
        var restoredMap = ToRouteMap(restoredRoutes);
        var failedConfirm = attemptedRoutes.Any(change => !restoredMap.TryGetValue(change.Key, out var metric) || metric != change.Before)
            || attemptedIfaces.Any(change => !ConfirmInterfaceWithFallback(restoredRoutes, change.Key, change.Before));

        if (failedConfirm || (!allowExternalConflicts && skippedExternal > 0))
            throw new InvalidOperationException("Some saved routes or interface metrics were changed externally. Recovery is retained.");

        return new RestoreResult(attemptedRoutes.Count, attemptedIfaces.Count, skippedMissing, skippedExternal);
    }

    private InterfaceMetricState? ReadCurrentInterfaceState(IReadOnlyList<DefaultRoute> routes, InterfaceKey key)
    {
        var sample = routes.FirstOrDefault(row => row.Key.AdapterId == key.AdapterId && row.Key.Family == key.Family);
        if (sample is not null) return new InterfaceMetricState(sample.InterfaceMetric, sample.AutomaticMetric);
        return store.ReadInterface(key);
    }

    private bool ConfirmInterfaceWithFallback(IReadOnlyList<DefaultRoute> routes, InterfaceKey key, InterfaceMetricState expected)
    {
        var current = ReadCurrentInterfaceState(routes, key);
        return current is not null && MatchesInterface(current, expected);
    }

    private void Persist(RouteJournal journal)
    {
        var hasOrigIf = journal.OriginalInterfaces is { Count: > 0 };
        var hasPendIf = journal.PendingInterfaces is { Count: > 0 };
        if (journal.Original.Count == 0 && journal.Pending is null && !hasOrigIf && !hasPendIf)
            File.Delete(path);
        else
            JsonFile.Write(path, journal);
    }

    private static bool ConfirmInterface(IReadOnlyList<DefaultRoute> routes, InterfaceKey key, InterfaceMetricState expected)
    {
        var sample = routes.FirstOrDefault(row => row.Key.AdapterId == key.AdapterId && row.Key.Family == key.Family);
        return sample is not null && MatchesInterface(new(sample.InterfaceMetric, sample.AutomaticMetric), expected);
    }

    private static bool MatchesInterface(InterfaceMetricState actual, InterfaceMetricState expected) =>
        expected.Automatic ? actual.Automatic : !actual.Automatic && actual.Metric == expected.Metric;

    private static Dictionary<RouteKey, uint> ToRouteMap(IReadOnlyList<DefaultRoute> routes)
    {
        var map = new Dictionary<RouteKey, uint>(routes.Count);
        foreach (var route in routes)
        {
            if (!map.TryGetValue(route.Key, out var existing) || route.Metric < existing)
                map[route.Key] = route.Metric;
        }
        return map;
    }

    private static ulong Effective(DefaultRoute route) => (ulong)route.Metric + route.InterfaceMetric;
}
