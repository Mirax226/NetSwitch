using System.Drawing.Drawing2D;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class DownloadSuggestToast : Form
{
    private readonly System.Windows.Forms.Timer countdownTimer = new() { Interval = 100 };
    private readonly RoundedButton fastButton = new() { Text = "Fast Download", Variant = ButtonVariant.Primary, AutoSize = false };
    private readonly RoundedButton optionsButton = new() { Text = "Options…", Variant = ButtonVariant.Default, AutoSize = false };
    private readonly RoundedButton closeButton = new() { Text = "×", Variant = ButtonVariant.Ghost, AutoSize = false };

    private readonly Font titleFont = new("Segoe UI Semibold", 9.5f);
    private readonly Font subFont = new("Segoe UI", 8.25f);
    private readonly Font badgeFont = new("Segoe UI Semibold", 7.75f);

    private ThemePalette palette = ThemePalette.DarkTheme;
    private DownloadLinkSuggestion? current;
    private string subtitleText = "";
    private Action<DownloadLinkSuggestion>? onFastDownload;
    private Action<DownloadLinkSuggestion>? onConfigure;
    private int totalMs = 14000;
    private int remainingMs = 14000;

    internal DownloadSuggestToast()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(ThemePalette.Scale(this, 404), ThemePalette.Scale(this, 102));

        fastButton.Click += (_, _) =>
        {
            countdownTimer.Stop();
            Hide();
            if (current is not null) onFastDownload?.Invoke(current);
        };
        optionsButton.Click += (_, _) =>
        {
            countdownTimer.Stop();
            Hide();
            if (current is not null) onConfigure?.Invoke(current);
        };
        closeButton.Click += (_, _) =>
        {
            countdownTimer.Stop();
            Hide();
        };

        Controls.AddRange([fastButton, optionsButton, closeButton]);

        countdownTimer.Tick += (_, _) =>
        {
            remainingMs -= countdownTimer.Interval;
            if (remainingMs <= 0)
            {
                countdownTimer.Stop();
                Hide();
                return;
            }
            Invalidate();
        };

        LayoutButtons();
        ApplyTheme(ThemePalette.DarkTheme);
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyRoundedCorners(Handle);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Surface;
        fastButton.ApplyTheme(theme);
        optionsButton.ApplyTheme(theme);
        closeButton.ApplyTheme(theme);
        LayoutButtons();
        Invalidate();
    }

    internal void ShowSuggestion(
        DownloadLinkSuggestion suggestion,
        int activeNetworkCount,
        string networksSummary,
        Action<DownloadLinkSuggestion> fastAction,
        Action<DownloadLinkSuggestion> configureAction)
    {
        current = suggestion;
        onFastDownload = fastAction;
        onConfigure = configureAction;
        subtitleText = activeNetworkCount > 1
            ? $"Combine {activeNetworkCount} networks • {networksSummary}"
            : $"Multi-WAN ready • {networksSummary}";
        totalMs = 14000;
        remainingMs = totalMs;

        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var pad = ThemePalette.Scale(this, 16);
        Location = new Point(area.Right - Width - pad, area.Bottom - Height - pad);

        LayoutButtons();
        countdownTimer.Stop();
        countdownTimer.Start();
        Show();
        Invalidate();
    }

    private void LayoutButtons()
    {
        var pad = ThemePalette.Scale(this, 12);
        closeButton.Size = new Size(ThemePalette.Scale(this, 24), ThemePalette.Scale(this, 24));
        closeButton.Location = new Point(Width - closeButton.Width - ThemePalette.Scale(this, 8), ThemePalette.Scale(this, 8));

        var btnH = ThemePalette.Scale(this, 28);
        var btnY = Height - btnH - ThemePalette.Scale(this, 12);
        fastButton.Size = new Size(ThemePalette.Scale(this, 114), btnH);
        fastButton.Location = new Point(Width - fastButton.Width - pad, btnY);

        optionsButton.Size = new Size(ThemePalette.Scale(this, 82), btnH);
        optionsButton.Location = new Point(fastButton.Left - optionsButton.Width - ThemePalette.Scale(this, 8), btnY);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var bg = new LinearGradientBrush(rect, palette.SurfaceSheen, palette.Surface, LinearGradientMode.Vertical))
            g.FillRectangle(bg, rect);
        using (var border = new Pen(palette.BorderHover, 1f))
            g.DrawRectangle(border, rect);

        // Gradient left accent bar (Blue -> Violet Plexo style)
        var stripeRect = new Rectangle(0, 0, ThemePalette.Scale(this, 4), Height);
        using (var stripe = new LinearGradientBrush(stripeRect, palette.Accent, palette.Info, LinearGradientMode.Vertical))
            g.FillRectangle(stripe, stripeRect);

        var leftX = ThemePalette.Scale(this, 14);
        var topW = Math.Max(80, closeButton.Left - leftX - ThemePalette.Scale(this, 8));

        // Top line: Category pill + Filename
        var catText = current?.Category.ToString() ?? "File";
        var pillW = Math.Min(ThemePalette.Scale(this, 84), TextRenderer.MeasureText(catText, badgeFont).Width + ThemePalette.Scale(this, 14));
        var pillRect = new Rectangle(leftX, ThemePalette.Scale(this, 12), pillW, ThemePalette.Scale(this, 20));
        using (var pp = UiDraw.RoundedRect(pillRect, ThemePalette.Scale(this, 10)))
        using (var pb = new SolidBrush(palette.AccentSoft))
            g.FillPath(pb, pp);
        TextRenderer.DrawText(g, catText, badgeFont, pillRect, palette.AccentLight,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        var nameX = pillRect.Right + ThemePalette.Scale(this, 8);
        var nameW = Math.Max(60, closeButton.Left - nameX - ThemePalette.Scale(this, 6));
        TextRenderer.DrawText(g, current?.FileName ?? "Downloadable file detected", titleFont,
            new Rectangle(nameX, ThemePalette.Scale(this, 10), nameW, ThemePalette.Scale(this, 24)),
            palette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Subtitle
        TextRenderer.DrawText(g, subtitleText, subFont,
            new Rectangle(leftX, ThemePalette.Scale(this, 36), topW, ThemePalette.Scale(this, 20)),
            palette.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Left hint beside buttons
        var hintW = Math.Max(40, optionsButton.Left - leftX - ThemePalette.Scale(this, 8));
        TextRenderer.DrawText(g, "Plexo Multi-WAN", badgeFont,
            new Rectangle(leftX, fastButton.Top, hintW, fastButton.Height),
            palette.TextMuted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Bottom countdown bar
        var barH = Math.Max(3, ThemePalette.Scale(this, 3));
        var progress = totalMs > 0 ? Math.Clamp((float)remainingMs / totalMs, 0f, 1f) : 0f;
        var barW = (int)Math.Round(Width * progress);
        if (barW > 0)
        {
            using var barBrush = new LinearGradientBrush(new Rectangle(0, Height - barH, Math.Max(1, Width), barH), palette.Accent, palette.Info, LinearGradientMode.Horizontal);
            g.FillRectangle(barBrush, 0, Height - barH, barW, barH);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            countdownTimer.Dispose();
            titleFont.Dispose();
            subFont.Dispose();
            badgeFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
