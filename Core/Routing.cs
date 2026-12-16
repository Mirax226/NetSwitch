namespace NetSwitch.Core;

public sealed record RouteKey(string AdapterId, int Family, string Gateway);
public sealed record DefaultRoute(RouteKey Key, uint Metric, uint InterfaceMetric);
public sealed record RouteChange(RouteKey Key, uint Before, uint After);
public sealed record RouteJournal(List<RouteChange> Original, List<RouteChange>? Pending);

public interface IRouteStore
{
    IReadOnlyList<DefaultRoute> Read();
    void Replace(RouteChange change);
}

public sealed class RouteTransaction(IRouteStore store, string path)
{
    public bool RecoveryPending => File.Exists(path);

    public void Switch(string target, HashSet<string> managed, HashSet<int> usableFamilies, Func<bool> verify)
    {
        var existing = JsonFile.Read<RouteJournal>(path) ?? new([], null);
        if (existing.Pending is not null) throw new InvalidOperationException("Resolve the interrupted switch first.");
        var routes = store.Read();
        var changes = new List<RouteChange>();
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
            if (competing.All(route => Effective(route) > Effective(preferred))) continue;
            var preferredMetric = Math.Min(preferred.Metric, 1);
            var targetEffective = (ulong)preferred.InterfaceMetric + preferredMetric;
            if (competing.Any(route => !managed.Contains(route.Key.AdapterId) && Effective(route) <= targetEffective))
                throw new InvalidOperationException("An unmanaged default route has precedence.");
            Add(preferred, preferredMetric);
            foreach (var route in competing.Where(route => Effective(route) <= targetEffective))
                Add(route, checked((uint)(targetEffective + 15 - route.InterfaceMetric)));
        }

        if (changes.Count == 0)
        {
            if (!verify()) throw new InvalidOperationException("Windows selected a different outbound interface.");
            return;
        }

        foreach (var change in changes)
        {
            var baseline = existing.Original.Find(item => item.Key == change.Key);
            if (baseline is not null && baseline.After != change.Before)
                throw new InvalidOperationException("Windows or another application changed a managed route.");
        }

        JsonFile.Write(path, existing with { Pending = changes });
        try
        {
            // Demote competitors first so the intended target never loses to a newly lowered metric.
            foreach (var change in changes.OrderByDescending(item => item.After > item.Before))
                store.Replace(change);
            var current = store.Read().ToDictionary(row => row.Key, row => row.Metric);
            if (changes.Any(change => !current.TryGetValue(change.Key, out var metric) || metric != change.After) || !verify())
                throw new InvalidOperationException("The selected routes did not pass outbound verification.");

            var original = existing.Original.ToDictionary(item => item.Key);
            foreach (var change in changes)
            {
                var before = original.TryGetValue(change.Key, out var first) ? first.Before : change.Before;
                if (before == change.After) original.Remove(change.Key);
                else original[change.Key] = change with { Before = before };
            }
            Persist(new(original.Values.ToList(), null));
        }
        catch
        {
            Revert(changes.AsEnumerable().Reverse());
            Persist(existing);
            throw;
        }

        void Add(DefaultRoute route, uint metric)
        {
            if (route.Metric != metric) changes.Add(new(route.Key, route.Metric, metric));
        }
    }

    public void Restore()
    {
        var journal = JsonFile.Read<RouteJournal>(path);
        if (journal is null) return;
        if (journal.Pending is { } pending)
        {
            Revert(pending.AsEnumerable().Reverse());
            journal = journal with { Pending = null };
            Persist(journal);
        }
        Revert(journal.Original.AsEnumerable().Reverse());
        File.Delete(path);
    }

    private void Revert(IEnumerable<RouteChange> changes)
    {
        var current = store.Read().ToDictionary(row => row.Key, row => row.Metric);
        var unresolved = 0;
        foreach (var change in changes)
        {
            if (!current.TryGetValue(change.Key, out var metric)) { unresolved++; continue; }
            if (metric == change.Before) continue;
            if (metric != change.After) { unresolved++; continue; }
            store.Replace(new(change.Key, change.After, change.Before));
        }
        var restored = store.Read().ToDictionary(row => row.Key, row => row.Metric);
        if (unresolved != 0 || changes.Any(change => !restored.TryGetValue(change.Key, out var metric) || metric != change.Before))
            throw new InvalidOperationException("Some saved routes are missing or changed externally. Recovery is retained.");
    }

    private void Persist(RouteJournal journal)
    {
        if (journal.Original.Count == 0 && journal.Pending is null) File.Delete(path);
        else JsonFile.Write(path, journal);
    }

    private static ulong Effective(DefaultRoute route) => (ulong)route.Metric + route.InterfaceMetric;
}
