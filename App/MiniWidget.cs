using System.Drawing.Drawing2D;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class MiniWidget : Form
{
    private readonly Action onOpenDashboard;
    private readonly Action onSwitchNextBest;
    private readonly Action onHideRequested;
    private readonly ToolStripMenuItem openMenuItem = new();
    private readonly ToolStripMenuItem nextBestMenuItem = new();
    private readonly ToolStripMenuItem hideMenuItem = new();
    private readonly ContextMenuStrip menu = new();
    private readonly System.Windows.Forms.Timer fullscreenTimer = new() { Interval = 1000 };
    private bool edgeSnapEnabled = true;
    private bool autoHideFullscreen = true;
    private bool hiddenByFullscreen;
    private bool userVisible;

    private ThemePalette palette = ThemePalette.DarkTheme;
    private string adapterName = "NetSwitch";
    private string latencyText = "—";
    private string trafficText = "↓ 0 B/s  ↑ 0 B/s";
    private Color dotColor = ThemePalette.DarkTheme.Accent;
    private bool dragging;
    private Point dragOffset;

    private readonly Font nameFont = new("Segoe UI Semibold", 8.75f);
    private readonly Font metaFont = new("Segoe UI", 8f);

    internal MiniWidget(Action onOpenDashboard, Action onSwitchNextBest, Action onHideRequested)
    {
        this.onOpenDashboard = onOpenDashboard;
        this.onSwitchNextBest = onSwitchNextBest;
        this.onHideRequested = onHideRequested;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Opacity = 0.96;
        Cursor = Cursors.SizeAll;

        ClientSize = new Size(ThemePalette.Scale(this, 296), ThemePalette.Scale(this, 44));
        var area = Screen.PrimaryScreen?.WorkingArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Right - Width - ThemePalette.Scale(this, 18), area.Top + ThemePalette.Scale(this, 18));

        openMenuItem.Click += (_, _) => onOpenDashboard();
        nextBestMenuItem.Click += (_, _) => onSwitchNextBest();
        hideMenuItem.Click += (_, _) => onHideRequested();
        menu.Items.Add(openMenuItem);
        menu.Items.Add(nextBestMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(hideMenuItem);
        ApplyLocalization();
        ContextMenuStrip = menu;

        fullscreenTimer.Tick += (_, _) => CheckFullscreen();
        fullscreenTimer.Start();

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

    internal void ApplyLocalization()
    {
        openMenuItem.Text = Strings.T("Open NetSwitch");
        nextBestMenuItem.Text = Strings.T("Switch to Next Best");
        hideMenuItem.Text = Strings.T("Hide Floating Widget");
        Invalidate();
    }

    internal void ConfigureBehavior(bool edgeSnap, bool hideFullscreen)
    {
        edgeSnapEnabled = edgeSnap;
        autoHideFullscreen = hideFullscreen;
        if (!autoHideFullscreen && hiddenByFullscreen && userVisible)
        {
            hiddenByFullscreen = false;
            NonActivatingWindow.ShowNoActivate(this);
        }
    }

    internal void SetUserVisible(bool visible)
    {
        userVisible = visible;
        hiddenByFullscreen = false;
        if (visible) NonActivatingWindow.ShowNoActivate(this);
        else Hide();
    }

    private void CheckFullscreen()
    {
        if (!userVisible || !autoHideFullscreen || dragging) return;
        var fs = FullscreenDetector.IsFullscreenAppActive();
        if (fs && Visible)
        {
            hiddenByFullscreen = true;
            Hide();
        }
        else if (!fs && hiddenByFullscreen && !Visible)
        {
            hiddenByFullscreen = false;
            NonActivatingWindow.ShowNoActivate(this);
        }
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
        ThemePalette.StyleMenu(menu, theme);
        Invalidate();
    }

    internal void UpdateDisplay(string name, Health? health, bool paused, double? latencyMs, TrafficSnapshot? traffic)
    {
        var nextName = string.IsNullOrWhiteSpace(name) ? "NetSwitch" : name;
        var nextLat = paused ? Strings.T("Paused") : latencyMs is { } ms ? $"{ms:0} ms" : "—";
        var nextTraffic = traffic is null
            ? "↓ 0 B/s  ↑ 0 B/s"
            : $"↓ {TrafficFormat.Rate(traffic.RxBytesPerSec)}  ↑ {TrafficFormat.Rate(traffic.TxBytesPerSec)}";
        var nextDot = paused ? palette.TextSecondary : health switch
        {
            Health.Excellent or Health.Good => palette.Success,
            Health.Fair or Health.Recovering => palette.Warning,
            Health.Poor or Health.Offline => palette.Danger,
            _ => palette.Accent
        };

        if (adapterName == nextName && latencyText == nextLat && trafficText == nextTraffic && dotColor == nextDot) return;
        adapterName = nextName;
        latencyText = nextLat;
        trafficText = nextTraffic;
        dotColor = nextDot;
        Invalidate();
    }

    internal void PlaceAt(int? x, int? y)
    {
        if (x is { } px && y is { } py)
            Bounds = ThemePalette.ClampToScreen(new Rectangle(px, py, Width, Height));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            dragging = true;
            dragOffset = e.Location;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging)
        {
            var next = new Point(Left + e.X - dragOffset.X, Top + e.Y - dragOffset.Y);
            Location = ThemePalette.ClampToScreen(new Rectangle(next, Size)).Location;
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (dragging && edgeSnapEnabled)
        {
            var area = Screen.FromControl(this).WorkingArea;
            var snap = ThemePalette.Scale(this, 18);
            var pad = ThemePalette.Scale(this, 8);
            var x = Left;
            var y = Top;
            if (Math.Abs(Left - area.Left) <= snap) x = area.Left + pad;
            else if (Math.Abs(Right - area.Right) <= snap) x = area.Right - Width - pad;
            if (Math.Abs(Top - area.Top) <= snap) y = area.Top + pad;
            else if (Math.Abs(Bottom - area.Bottom) <= snap) y = area.Bottom - Height - pad;
            Location = new Point(x, y);
        }
        dragging = false;
        base.OnMouseUp(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) onOpenDashboard();
        base.OnMouseDoubleClick(e);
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

        var dotSize = ThemePalette.Scale(this, 9);
        var dotX = ThemePalette.Scale(this, 12);
        var dotY = (Height - dotSize) / 2;
        using (var halo = new SolidBrush(Color.FromArgb(65, dotColor)))
            g.FillEllipse(halo, dotX - 3, dotY - 3, dotSize + 6, dotSize + 6);
        using (var dot = new SolidBrush(dotColor))
            g.FillEllipse(dot, dotX, dotY, dotSize, dotSize);

        var textX = dotX + dotSize + ThemePalette.Scale(this, 10);
        var latW = ThemePalette.Scale(this, 56);
        var topW = Math.Max(40, Width - textX - latW - ThemePalette.Scale(this, 10));
        var topRect = new Rectangle(textX, ThemePalette.Scale(this, 4), topW, Height / 2 - 2);
        var latRect = new Rectangle(Width - latW - ThemePalette.Scale(this, 10), ThemePalette.Scale(this, 4), latW, Height / 2 - 2);
        var botRect = new Rectangle(textX, Height / 2, Math.Max(40, Width - textX - ThemePalette.Scale(this, 10)), Height / 2 - 3);

        TextRenderer.DrawText(g, adapterName, nameFont, topRect, palette.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, latencyText, nameFont, latRect, dotColor,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, trafficText, metaFont, botRect, palette.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            fullscreenTimer.Dispose();
            menu.Dispose();
            nameFont.Dispose();
            metaFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
