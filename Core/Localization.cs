namespace NetSwitch.Core;

public static class Strings
{
    private static readonly Dictionary<string, string> Persian = new(StringComparer.Ordinal)
    {
        ["Settings"] = "تنظیمات",
        ["Restore"] = "بازگردانی",
        ["Enable Switching"] = "فعال‌سازی سوییچ",
        ["Pause"] = "توقف",
        ["Resume"] = "ادامه",
        ["Widget"] = "ویجت",
        ["Insights"] = "ابزارها و آمار",
        ["Diagnostics"] = "عیب‌یابی",
        ["History"] = "تاریخچه",
        ["Use Manually"] = "انتخاب دستی",
        ["Inspect"] = "بررسی",
        ["More ▾"] = "بیشتر ▾",
        ["Smart Auto"] = "هوشمند",
        ["Priority"] = "اولویت",
        ["Manual"] = "دستی",
        ["Switching Active"] = "سوییچ فعال",
        ["Monitoring Only"] = "فقط پایش",
        ["Paused"] = "متوقف",
        ["Recovery Pending"] = "نیاز به بازیابی",
        ["Quiet Mode"] = "حالت سکوت",
        ["Undo Switch"] = "بازگشت سوییچ",
        ["Downloads"] = "دانلودها",
        ["Fast Download"] = "دانلود سریع",
        ["Slow Mode"] = "حالت آرام"
    };

    public static string T(string key, string? language)
    {
        if (string.Equals(language, "فارسی", StringComparison.Ordinal) && Persian.TryGetValue(key, out var fa))
            return fa;
        return key;
    }
}
