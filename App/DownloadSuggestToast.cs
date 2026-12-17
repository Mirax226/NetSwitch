using System.Drawing.Drawing2D;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class DownloadSuggestToast : Form
{
    private const int BaseWidth = 404;
    private const int BaseHeight = 102;

    private readonly System.Windows.Forms.Timer countdownTimer = new() { Interval = 100 };
    private readonly RoundedButton fastButton = new() { Text = Strings.T("Fast Download"), Variant = ButtonVariant.Primary, AutoSize = false, TabStop = false };
    private readonly RoundedButton optionsButton = new() { Text = Strings.T("Options…"), Variant = ButtonVariant.Default, AutoSize = false, TabStop = false };
    private readonly RoundedButton closeButton = new() { Text = "×", Variant = ButtonVariant.Ghost, AutoSize = false, TabStop = false };

    private Font titleFont = new("Segoe UI Semibold", 9.5f);
    private Font subFont = new("Segoe UI", 8.25f);
    private Font badgeFont = new("Segoe UI Semibold", 7.75f);

    private ThemePalette palette = ThemePalette.DarkTheme;
    private Settings? layoutSettings;
    private Rectangle? avoidOtherRect;
    private Action<Point>? onMoved;
    private float scaleFactor = 1f;
    private DownloadLinkSuggestion? current;
    private string subtitleText = "";
    private Action<DownloadLinkSuggestion>? onFastDownload;
    private Action<DownloadLinkSuggestion>? onConfigure;
    private int totalMs = 14000;
    private int remainingMs = 14000;
    private bool dragging;
    private bool hovered;
    private bool movedByDrag;
    private Point dragOffset;

    internal DownloadSuggestToast()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Cursor = Cursors.SizeAll;
        ClientSize = new Size(ThemePalette.Scale(this, BaseWidth), ThemePalette.Scale(this, BaseHeight));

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
            if (dragging || hovered) return;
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

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NonActivatingWindow.WsExNoActivate | NonActivatingWindow.WsExToolWindow | NonActivatingWindow.WsExTopMost;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NonActivatingWindow.WmMouseActivate)
        {
            m.Result = (IntPtr)NonActivatingWindow.MaNoActivate;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyRoundedCorners(Handle);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Surface;
        fastButton.Text = Strings.T("Fast Download");
        optionsButton.Text = Strings.T("Options…");
        fastButton.ApplyTheme(theme);
        optionsButton.ApplyTheme(theme);
        closeButton.ApplyTheme(theme);
        LayoutButtons();
        Invalidate();
    }

    internal void ConfigureLayout(Settings settings, Rectangle? avoidRect = null, Action<Point>? onUserMoved = null)
    {
        layoutSettings = settings;
        avoidOtherRect = avoidRect;
        onMoved = onUserMoved;
        ApplyScale(settings.PopupScalePercent);
    }

    private void ApplyScale(int scalePercent)
    {
        var nextFactor = Math.Clamp(scalePercent, 80, 150) / 100f;
        var nextSize = PopupPlacement.ComputeSize(this, BaseWidth, BaseHeight, scalePercent);
        if (Math.Abs(scaleFactor - nextFactor) > 0.01f)
        {
            scaleFactor = nextFactor;
            var oldTitle = titleFont;
            var oldSub = subFont;
            var oldBadge = badgeFont;
            titleFont = new Font("Segoe UI Semibold", Math.Clamp(9.5f * scaleFactor, 8f, 14f));
            subFont = new Font("Segoe UI", Math.Clamp(8.25f * scaleFactor, 7.25f, 12f));
            badgeFont = new Font("Segoe UI Semibold", Math.Clamp(7.75f * scaleFactor, 7f, 11f));
            oldTitle.Dispose();
            oldSub.Dispose();
            oldBadge.Dispose();
        }
        if (ClientSize != nextSize) ClientSize = nextSize;
        LayoutButtons();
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
        fastButton.Text = Strings.T("Fast Download");
        optionsButton.Text = Strings.T("Options…");
        subtitleText = activeNetworkCount > 1
            ? Strings.F("Combine {0} networks • {1}", activeNetworkCount, networksSummary)
            : Strings.F("Multi-WAN ready • {0}", networksSummary);
        totalMs = 14000;
        remainingMs = totalMs;

        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var pad = ThemePalette.Scale(this, 16);
        Location = layoutSettings is not null
            ? PopupPlacement.ComputeLocation(area, Size, layoutSettings, pad, avoidOtherRect)
            : new Point(area.Right - Width - pad, area.Bottom - Height - pad);

        LayoutButtons();
        countdownTimer.Stop();
        countdownTimer.Start();
        NonActivatingWindow.ShowNoActivate(this);
        Invalidate();
    }

    private int S(int px) => Math.Max(1, (int)Math.Round(ThemePalette.Scale(this, px) * scaleFactor));

    private void LayoutButtons()
    {
        var pad = S(12);
        closeButton.Size = new Size(S(24), S(24));
        closeButton.Location = new Point(Width - closeButton.Width - S(8), S(8));

        var btnH = S(28);
        var btnY = Height - btnH - S(12);
        fastButton.Size = new Size(S(116), btnH);
        fastButton.Location = new Point(Width - fastButton.Width - pad, btnY);

        optionsButton.Size = new Size(S(84), btnH);
        optionsButton.Location = new Point(fastButton.Left - optionsButton.Width - S(8), btnY);
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            dragging = true;
            movedByDrag = false;
            dragOffset = e.Location;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging)
        {
            var next = new Point(Left + e.X - dragOffset.X, Top + e.Y - dragOffset.Y);
            var clamped = ThemePalette.ClampToScreen(new Rectangle(next, Size)).Location;
            if (clamped != Location)
            {
                movedByDrag = true;
                Location = clamped;
            }
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (dragging)
        {
            dragging = false;
            if (movedByDrag) onMoved?.Invoke(Location);
        }
        base.OnMouseUp(e);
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

        var stripeRect = new Rectangle(0, 0, S(4), Height);
        using (var stripe = new LinearGradientBrush(stripeRect, palette.Accent, palette.Info, LinearGradientMode.Vertical))
            g.FillRectangle(stripe, stripeRect);

        var leftX = S(14);
        var topW = Math.Max(80, closeButton.Left - leftX - S(8));

        var catKey = current?.Category.ToString() ?? "File";
        var catText = Strings.T(catKey);
        var pillW = Math.Min(S(88), TextRenderer.MeasureText(catText, badgeFont).Width + S(14));
        var pillRect = new Rectangle(leftX, S(12), pillW, S(20));
        using (var pp = UiDraw.RoundedRect(pillRect, S(10)))
        using (var pb = new SolidBrush(palette.AccentSoft))
            g.FillPath(pb, pp);
        TextRenderer.DrawText(g, catText, badgeFont, pillRect, palette.AccentLight,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        var nameX = pillRect.Right + S(8);
        var nameW = Math.Max(60, closeButton.Left - nameX - S(6));
        TextRenderer.DrawText(g, current?.FileName ?? Strings.T("Downloadable file detected"), titleFont,
            new Rectangle(nameX, S(10), nameW, S(24)),
            palette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        TextRenderer.DrawText(g, subtitleText, subFont,
            new Rectangle(leftX, S(36), topW, S(20)),
            palette.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var hintW = Math.Max(40, optionsButton.Left - leftX - S(8));
        TextRenderer.DrawText(g, Strings.T("Plexo Multi-WAN"), badgeFont,
            new Rectangle(leftX, fastButton.Top, hintW, fastButton.Height),
            palette.TextMuted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var barH = Math.Max(3, S(3));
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
