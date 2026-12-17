using System.Runtime.InteropServices;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class DownloadCatcher
{
    internal const int WmClipboardUpdate = 0x031D;

    private readonly HashSet<string> seenUrls = new(StringComparer.OrdinalIgnoreCase);
    private IntPtr registeredHwnd;

    internal void Register(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || registeredHwnd == hwnd) return;
        Unregister();
        if (AddClipboardFormatListener(hwnd))
            registeredHwnd = hwnd;
    }

    internal void Unregister()
    {
        if (registeredHwnd == IntPtr.Zero) return;
        _ = RemoveClipboardFormatListener(registeredHwnd);
        registeredHwnd = IntPtr.Zero;
    }

    internal DownloadLinkSuggestion? InspectClipboard(string? excludedDomainsCsv)
    {
        try
        {
            if (!Clipboard.ContainsText()) return null;
            var text = Clipboard.GetText();
            var suggestion = DownloadUrlClassifier.Analyze(text, excludedDomainsCsv);
            if (suggestion is null) return null;
            if (!seenUrls.Add(suggestion.Url)) return null;
            if (seenUrls.Count > 250) seenUrls.Clear();
            return suggestion;
        }
        catch
        {
            return null;
        }
    }

    internal void MarkSeen(string url) => seenUrls.Add(url);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
}
