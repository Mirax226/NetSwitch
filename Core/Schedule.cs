using System.Globalization;

namespace NetSwitch.Core;

public sealed record ScheduleRule(
    string Id,
    string Name,
    bool Enabled,
    string StartTime,
    string? EndTime,
    int[] DaysOfWeek,
    string AdapterId,
    string AdapterLabel = "",
    bool FallbackIfOffline = true);

public sealed record ScheduleEvaluation(
    ScheduleRule? ActiveWindowRule,
    ScheduleRule? TriggeredPointRule);

public static class ScheduleEvaluator
{
    public static bool TryParseTime(string? text, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        return TimeOnly.TryParseExact(text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    public static bool IsDayAllowed(int[]? days, DayOfWeek day) =>
        days is null || days.Length == 0 || days.Contains((int)day);

    public static bool IsInWindow(ScheduleRule rule, DateTimeOffset localNow)
    {
        if (!rule.Enabled || string.IsNullOrWhiteSpace(rule.EndTime)) return false;
        if (!TryParseTime(rule.StartTime, out var start) || !TryParseTime(rule.EndTime, out var end)) return false;
        if (start == end) return false;

        var nowTime = TimeOnly.FromDateTime(localNow.DateTime);
        if (start < end)
            return IsDayAllowed(rule.DaysOfWeek, localNow.DayOfWeek) && nowTime >= start && nowTime < end;

        // Overnight wrap (e.g. 23:00 -> 07:00)
        return (nowTime >= start && IsDayAllowed(rule.DaysOfWeek, localNow.DayOfWeek)) ||
               (nowTime < end && IsDayAllowed(rule.DaysOfWeek, localNow.AddDays(-1).DayOfWeek));
    }

    public static ScheduleEvaluation Evaluate(
        IReadOnlyList<ScheduleRule>? rules,
        DateTimeOffset localNow,
        IReadOnlyDictionary<string, DateOnly>? lastPointTriggers = null)
    {
        if (rules is null || rules.Count == 0)
            return new ScheduleEvaluation(null, null);

        ScheduleRule? activeWindow = null;
        ScheduleRule? triggeredPoint = null;
        var today = DateOnly.FromDateTime(localNow.DateTime);
        var nowMinutes = localNow.DateTime.Hour * 60 + localNow.DateTime.Minute;

        foreach (var rule in rules)
        {
            if (rule is null || !rule.Enabled || string.IsNullOrWhiteSpace(rule.AdapterId)) continue;

            if (!string.IsNullOrWhiteSpace(rule.EndTime))
            {
                if (activeWindow is null && IsInWindow(rule, localNow))
                    activeWindow = rule;
            }
            else if (triggeredPoint is null && TryParseTime(rule.StartTime, out var start))
            {
                var startMinutes = start.Hour * 60 + start.Minute;
                var delta = nowMinutes - startMinutes;
                var triggerDate = today;
                var triggerDay = localNow.DayOfWeek;

                // Handle crossing midnight within the 15-minute grace window (e.g. 23:55 checked at 00:03)
                if (delta < 0 && (nowMinutes + 1440 - startMinutes) is >= 0 and < 15)
                {
                    delta = nowMinutes + 1440 - startMinutes;
                    triggerDate = today.AddDays(-1);
                    triggerDay = localNow.AddDays(-1).DayOfWeek;
                }

                if (delta is >= 0 and < 15 && IsDayAllowed(rule.DaysOfWeek, triggerDay))
                {
                    var alreadyFired = lastPointTriggers is not null &&
                        lastPointTriggers.TryGetValue(rule.Id, out var firedDate) &&
                        firedDate == triggerDate;
                    if (!alreadyFired)
                        triggeredPoint = rule;
                }
            }
        }

        return new ScheduleEvaluation(activeWindow, triggeredPoint);
    }

    public static string FormatDays(int[]? days, string? language = null)
    {
        var lang = language ?? Strings.CurrentLanguage;
        if (days is null || days.Length == 0 || days.Distinct().Count() >= 7)
            return Strings.T("Every Day", lang);

        var set = days.Where(d => d is >= 0 and <= 6).Distinct().Order().ToArray();
        if (set.Length == 0) return Strings.T("Every Day", lang);
        if (set.SequenceEqual([1, 2, 3, 4, 5])) return Strings.T("Weekdays", lang);
        if (set.SequenceEqual([0, 6])) return Strings.T("Weekends", lang);

        var names = new[]
        {
            Strings.T("Sun", lang), Strings.T("Mon", lang), Strings.T("Tue", lang),
            Strings.T("Wed", lang), Strings.T("Thu", lang), Strings.T("Fri", lang), Strings.T("Sat", lang)
        };
        return string.Join(", ", set.Select(d => names[d]));
    }
}
