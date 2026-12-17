using System.Drawing.Drawing2D;

namespace NetSwitch;

internal sealed class SwitchToast : Form
{
    private Action onUndo;
    private readonly System.Windows.Forms.Timer countdownTimer = new() { Interval = 100 };
    private readonly RoundedButton undoButton = new() { Text = "Undo", Variant = ButtonVariant.Primary, AutoSize = false };
    private readonly RoundedButton closeButton = new() { Text = "×", Variant = ButtonVariant.Ghost, AutoSize = false };
    private readonly Font titleFont = new("Segoe UI Semibold", 9.5f);
    private readonly Font subFont = new("Segoe UI", 8.25f);

    private ThemePalette palette = ThemePalette.DarkTheme;
    private string titleText = "";
    private string detailText = "";
    private int totalMs = 10000;
    private int remainingMs = 10000;

    internal SwitchToast(Action onUndo)
    {
        this.onUndo = onUndo;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(ThemePalette.Scale(this, 368), ThemePalette.Scale(this, 82));

        undoButton.Click += (_, _) =>
        {
            countdownTimer.Stop();
            Hide();
            this.onUndo();
        };
        closeButton.Click += (_, _) =>
        {
            countdownTimer.Stop();
            Hide();
        };
        Controls.Add(undoButton);
        Controls.Add(closeButton);

        countdownTimer.Tick += (_, _) =>
        {
            remainingMs -= countdownTimer.Interval;
            if (remainingMs <= 0)
            {
                countdownTimer.Stop();
                Hide();
                return;
            }
            var sec = Math.Max(1, (int)Math.Ceiling(remainingMs / 1000.0));
            var txt = $"Undo ({sec}s)";
            if (undoButton.Text != txt) undoButton.Text = txt;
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
        undoButton.ApplyTheme(theme);
        closeButton.ApplyTheme(theme);
        LayoutButtons();
        Invalidate();
    }

    internal void ShowSwitch(string targetName, string reason, int seconds, Action? onUndoOverride = null)
    {
        if (onUndoOverride is not null) onUndo = onUndoOverride;
        titleText = $"Switched to {targetName}";
        detailText = string.IsNullOrWhiteSpace(reason) ? "Click Undo to switch back" : reason;
        totalMs = Math.Clamp(seconds, 3, 60) * 1000;
        remainingMs = totalMs;
        undoButton.Text = $"Undo ({Math.Clamp(seconds, 3, 60)}s)";
        LayoutButtons();

        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var pad = ThemePalette.Scale(this, 16);
        Location = new Point(area.Right - Width - pad, area.Bottom - Height - pad);

        countdownTimer.Stop();
        countdownTimer.Start();
        Show();
        Invalidate();
    }

    private void LayoutButtons()
    {
        var pad = ThemePalette.Scale(this, 10);
        closeButton.Size = new Size(ThemePalette.Scale(this, 24), ThemePalette.Scale(this, 24));
        closeButton.Location = new Point(Width - closeButton.Width - ThemePalette.Scale(this, 8), ThemePalette.Scale(this, 8));

        undoButton.Size = new Size(ThemePalette.Scale(this, 94), ThemePalette.Scale(this, 30));
        undoButton.Location = new Point(closeButton.Left - undoButton.Width - ThemePalette.Scale(this, 6), (Height - undoButton.Height) / 2);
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

        // Left accent indicator stripe
        using (var stripe = new SolidBrush(palette.Accent))
            g.FillRectangle(stripe, 0, 0, ThemePalette.Scale(this, 4), Height);

        var leftX = ThemePalette.Scale(this, 14);
        var textW = Math.Max(60, undoButton.Left - leftX - ThemePalette.Scale(this, 8));
        TextRenderer.DrawText(g, titleText, titleFont,
            new Rectangle(leftX, ThemePalette.Scale(this, 12), textW, ThemePalette.Scale(this, 22)),
            palette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, detailText, subFont,
            new Rectangle(leftX, ThemePalette.Scale(this, 36), textW, ThemePalette.Scale(this, 20)),
            palette.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Animated countdown progress bar along bottom edge
        var barH = Math.Max(3, ThemePalette.Scale(this, 3));
        var progress = totalMs > 0 ? Math.Clamp((float)remainingMs / totalMs, 0f, 1f) : 0f;
        var barW = (int)Math.Round(Width * progress);
        if (barW > 0)
        {
            using var barBrush = new SolidBrush(palette.AccentLight);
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
        }
        base.Dispose(disposing);
    }
}
