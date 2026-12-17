using System.Drawing.Drawing2D;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class SwitchToast : Form
{
    private const int BaseWidth = 368;
    private const int BaseHeight = 82;

    private Action onUndo;
    private Action? onTimeoutAction;
    private Action<Point>? onMoved;
    private string buttonCountdownKey = "Undo ({0}s)";
    private readonly System.Windows.Forms.Timer countdownTimer = new() { Interval = 100 };
    private readonly RoundedButton undoButton = new() { Text = Strings.T("Undo"), Variant = ButtonVariant.Primary, AutoSize = false, TabStop = false };
    private readonly RoundedButton closeButton = new() { Text = "×", Variant = ButtonVariant.Ghost, AutoSize = false, TabStop = false };
    private Font titleFont = new("Segoe UI Semibold", 9.5f);
    private Font subFont = new("Segoe UI", 8.25f);

    private ThemePalette palette = ThemePalette.DarkTheme;
    private Settings? layoutSettings;
    private Rectangle? avoidOtherRect;
    private float scaleFactor = 1f;
    private string titleText = "";
    private string detailText = "";
    private int totalMs = 10000;
    private int remainingMs = 10000;
    private bool dragging;
    private bool hovered;
    private bool movedByDrag;
    private Point dragOffset;

    internal SwitchToast(Action onUndo)
    {
        this.onUndo = onUndo;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Cursor = Cursors.SizeAll;
        ClientSize = new Size(ThemePalette.Scale(this, BaseWidth), ThemePalette.Scale(this, BaseHeight));

        undoButton.Click += (_, _) =>
        {
            countdownTimer.Stop();
            onTimeoutAction = null;
            Hide();
            this.onUndo();
        };
        closeButton.Click += (_, _) =>
        {
            countdownTimer.Stop();
            var hadTimeout = onTimeoutAction is not null;
            onTimeoutAction = null;
            Hide();
            if (hadTimeout) this.onUndo();
        };
        Controls.Add(undoButton);
        Controls.Add(closeButton);

        countdownTimer.Tick += (_, _) =>
        {
            if (dragging || hovered) return;
            remainingMs -= countdownTimer.Interval;
            if (remainingMs <= 0)
            {
                countdownTimer.Stop();
                var timeout = onTimeoutAction;
                onTimeoutAction = null;
                Hide();
                timeout?.Invoke();
                return;
            }
            var sec = Math.Max(1, (int)Math.Ceiling(remainingMs / 1000.0));
            var txt = Strings.F(buttonCountdownKey, sec);
            if (undoButton.Text != txt) undoButton.Text = txt;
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
        undoButton.ApplyTheme(theme);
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
            titleFont = new Font("Segoe UI Semibold", Math.Clamp(9.5f * scaleFactor, 8f, 14f));
            subFont = new Font("Segoe UI", Math.Clamp(8.25f * scaleFactor, 7.25f, 12f));
            oldTitle.Dispose();
            oldSub.Dispose();
        }
        if (ClientSize != nextSize) ClientSize = nextSize;
        LayoutButtons();
    }

    internal void ShowSwitch(string targetName, string reason, int seconds, Action? onUndoOverride = null)
    {
        if (onUndoOverride is not null) onUndo = onUndoOverride;
        onTimeoutAction = null;
        buttonCountdownKey = "Undo ({0}s)";
        titleText = Strings.F("Switched to {0}", targetName);
        detailText = string.IsNullOrWhiteSpace(reason) ? Strings.T("Click Undo to switch back") : Strings.T(reason);
        var clampedSec = Math.Clamp(seconds, 3, 60);
        totalMs = clampedSec * 1000;
        remainingMs = totalMs;
        undoButton.Text = Strings.F(buttonCountdownKey, clampedSec);
        PositionToast();
        LayoutButtons();

        countdownTimer.Stop();
        countdownTimer.Start();
        NonActivatingWindow.ShowNoActivate(this);
        Invalidate();
    }

    internal void ShowUpdateCountdown(string version, int seconds, Settings settings, Action onAutoInstall, Action? onCancel = null)
    {
        ConfigureLayout(settings, avoidRect: null, onUserMoved: null);
        onUndo = onCancel ?? (() => { });
        onTimeoutAction = onAutoInstall;
        buttonCountdownKey = "Later ({0}s)";
        titleText = Strings.F("Update v{0} ready to install", version);
        detailText = Strings.T("Restarting automatically — click Later to postpone");
        var clampedSec = Math.Clamp(seconds, 3, 60);
        totalMs = clampedSec * 1000;
        remainingMs = totalMs;
        undoButton.Text = Strings.F(buttonCountdownKey, clampedSec);
        PositionToast();
        LayoutButtons();

        countdownTimer.Stop();
        countdownTimer.Start();
        NonActivatingWindow.ShowNoActivate(this);
        Invalidate();
    }

    internal void ShowPreview(Settings settings, Action<Point>? onUserMoved)
    {
        ConfigureLayout(settings, avoidRect: null, onUserMoved: onUserMoved);
        onTimeoutAction = null;
        buttonCountdownKey = "Undo ({0}s)";
        titleText = Strings.T("Preview Popup — Drag to move");
        detailText = Strings.T("Position & size preview (no focus steal)");
        totalMs = 10000;
        remainingMs = totalMs;
        undoButton.Text = Strings.F(buttonCountdownKey, 10);
        onUndo = () => { };
        PositionToast();
        LayoutButtons();

        countdownTimer.Stop();
        countdownTimer.Start();
        NonActivatingWindow.ShowNoActivate(this);
        Invalidate();
    }

    private void PositionToast()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var pad = ThemePalette.Scale(this, 16);
        Location = layoutSettings is not null
            ? PopupPlacement.ComputeLocation(area, Size, layoutSettings, pad, avoidOtherRect)
            : new Point(area.Right - Width - pad, area.Bottom - Height - pad);
    }

    private int S(int px) => Math.Max(1, (int)Math.Round(ThemePalette.Scale(this, px) * scaleFactor));

    private void LayoutButtons()
    {
        closeButton.Size = new Size(S(24), S(24));
        closeButton.Location = new Point(Width - closeButton.Width - S(8), S(8));

        undoButton.Size = new Size(S(100), S(30));
        undoButton.Location = new Point(closeButton.Left - undoButton.Width - S(6), (Height - undoButton.Height) / 2);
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

        using (var stripe = new SolidBrush(palette.Accent))
            g.FillRectangle(stripe, 0, 0, S(4), Height);

        var leftX = S(14);
        var textW = Math.Max(60, undoButton.Left - leftX - S(8));
        TextRenderer.DrawText(g, titleText, titleFont,
            new Rectangle(leftX, S(12), textW, S(22)),
            palette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, detailText, subFont,
            new Rectangle(leftX, S(36), textW, S(20)),
            palette.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var barH = Math.Max(3, S(3));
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
