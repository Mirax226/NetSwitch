using System.Diagnostics;
using System.Drawing.Drawing2D;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class TrayFlyout : Form
{
    private readonly Action onOpenDashboard;
    private readonly Action<Mode> onSetMode;
    private readonly Action<string> onSwitchAdapter;
    private readonly Action onEnableSwitching;
    private readonly Action onTogglePause;
    private readonly Action onOpenDiagnostics;
    private readonly Action onOpenSettings;
    private readonly Action onExit;
    private readonly Action? onOpenInsights;
    private readonly Action? onToggleQuiet;
    private readonly Func<Adapter, string> displayName;
    private readonly Func<string, bool> isExcluded;

    private ThemePalette palette = ThemePalette.DarkTheme;
    private MonitorSnapshot? snapshot;
    private bool armed, paused, quiet;

    private readonly BrandBadge brandBadge = new();
    private readonly Label titleLabel = new() { AutoSize = true, Text = "NetSwitch" };
    private readonly StatusPill statePill = new();
    private readonly RoundedButton quietButton = new() { Text = Strings.T("Quiet"), Variant = ButtonVariant.Ghost };
    private readonly RoundedButton openButton = new() { Text = Strings.T("Open ↗"), Variant = ButtonVariant.Ghost };

    private readonly CardPanel heroCard = new() { Dock = DockStyle.Fill, Padding = new(12, 10, 12, 10), Margin = new(0, 0, 0, 8) };
    private readonly TableLayoutPanel heroLayout = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new(0) };
    private readonly Label heroName = new() { Dock = DockStyle.Top, AutoEllipsis = true };
    private readonly Label heroSub = new() { Dock = DockStyle.Top, AutoEllipsis = true };
    private readonly Label heroMetrics = new() { Dock = DockStyle.Top, AutoEllipsis = true };
    private readonly LatencySparkline miniSparkline = new();

    private readonly SegmentedBar modeBar = new(Strings.T("Smart Auto"), Strings.T("Priority"), Strings.T("Manual"));
    private readonly ConnectionListControl connectionList = new() { Dock = DockStyle.Fill };

    private readonly RoundedButton armButton = new() { Text = Strings.T("Enable Switching"), Variant = ButtonVariant.Primary };
    private readonly RoundedButton pauseButton = new() { Text = Strings.T("Pause"), Variant = ButtonVariant.Ghost };
    private readonly RoundedButton diagButton = new() { Text = Strings.T("Diag"), Variant = ButtonVariant.Ghost };
    private readonly RoundedButton settingsButton = new() { Text = Strings.T("Settings"), Variant = ButtonVariant.Ghost };
    private readonly RoundedButton exitButton = new() { Text = Strings.T("Exit"), Variant = ButtonVariant.Danger };

    private readonly Font titleFont = new("Segoe UI Bold", 12.5f, FontStyle.Bold);
    private readonly Font heroNameFont = new("Segoe UI Semibold", 12f);
    private readonly Font heroSubFont = new("Segoe UI", 8.25f);
    private readonly Font heroMetricsFont = new("Segoe UI Semibold", 8.5f);
    private readonly object slideAnimKey = new();
    private long lastDeactivatedTicks;
    private bool suppressModeEvent;
    private bool hiding;

    internal TrayFlyout(
        Func<Adapter, string> displayName,
        Func<string, bool> isExcluded,
        Action onOpenDashboard,
        Action<Mode> onSetMode,
        Action<string> onSwitchAdapter,
        Action onEnableSwitching,
        Action onTogglePause,
        Action onOpenDiagnostics,
        Action onOpenSettings,
        Action onExit,
        Action? onOpenInsights = null,
        Action? onToggleQuiet = null)
    {
        this.displayName = displayName;
        this.isExcluded = isExcluded;
        this.onOpenDashboard = onOpenDashboard;
        this.onSetMode = onSetMode;
        this.onSwitchAdapter = onSwitchAdapter;
        this.onEnableSwitching = onEnableSwitching;
        this.onTogglePause = onTogglePause;
        this.onOpenDiagnostics = onOpenDiagnostics;
        this.onOpenSettings = onOpenSettings;
        this.onExit = onExit;
        this.onOpenInsights = onOpenInsights;
        this.onToggleQuiet = onToggleQuiet;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new("Segoe UI", 9f);
        KeyPreview = true;

        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var w = Math.Min(ThemePalette.Scale(this, 420), Math.Max(320, area.Width - ThemePalette.Scale(this, 20)));
        var h = Math.Min(ThemePalette.Scale(this, 536), Math.Max(400, area.Height - ThemePalette.Scale(this, 20)));
        ClientSize = new Size(w, h);
        Build();
        ApplyTheme(ThemePalette.DarkTheme);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyRoundedCorners(Handle);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { DismissAnimated(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (Visible && !hiding)
        {
            lastDeactivatedTicks = Stopwatch.GetTimestamp();
            DismissAnimated();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(palette.BorderHover, 1f);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(12, 12, 12, 12), ColumnCount = 1, RowCount = 5 };
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 40)));  // 0: Header
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 150))); // 1: Hero + Sparkline
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 46)));  // 2: Mode SegmentedBar
        root.RowStyles.Add(new(SizeType.Percent, 100));                            // 3: Quick Connections List
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 46)));  // 4: Footer Actions
        Controls.Add(root);

        // Row 0: Header
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0, 0, 0, 6) };
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        header.ColumnStyles.Add(new(SizeType.AutoSize));

        var left = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new(0), Padding = new(0) };
        brandBadge.Margin = new(0, 1, 8, 0);
        titleLabel.Font = titleFont;
        titleLabel.Margin = new(0, 4, 8, 0);
        statePill.Margin = new(0, 3, 0, 0);
        left.Controls.AddRange([brandBadge, titleLabel, statePill]);
        header.Controls.Add(left, 0, 0);

        var rightHeader = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new(0), Padding = new(0) };
        openButton.Margin = new(4, 0, 0, 0);
        openButton.Click += (_, _) => { HideImmediate(); onOpenDashboard(); };
        quietButton.Margin = new(0, 0, 0, 0);
        quietButton.Visible = onToggleQuiet is not null;
        quietButton.Click += (_, _) => onToggleQuiet?.Invoke();
        rightHeader.Controls.AddRange([openButton, quietButton]);
        header.Controls.Add(rightHeader, 1, 0);
        root.Controls.Add(header, 0, 0);

        // Row 1: Hero Active Connection + Mini Sparkline
        heroLayout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 24)));
        heroLayout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 18)));
        heroLayout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 20)));
        heroLayout.RowStyles.Add(new(SizeType.Percent, 100));

        heroName.Font = heroNameFont;
        heroName.Text = Strings.T("Scanning…");
        heroSub.Font = heroSubFont;
        heroSub.Text = Strings.T("Waiting for probe results");
        heroMetrics.Font = heroMetricsFont;
        heroMetrics.Text = Strings.F("Score {0}  •  {1}  •  {2}", "—", "—", "—");
        miniSparkline.Margin = new(0, 4, 0, 0);
        heroLayout.Controls.Add(heroName, 0, 0);
        heroLayout.Controls.Add(heroSub, 0, 1);
        heroLayout.Controls.Add(heroMetrics, 0, 2);
        heroLayout.Controls.Add(miniSparkline, 0, 3);
        heroCard.Controls.Add(heroLayout);
        root.Controls.Add(heroCard, 0, 1);

        // Row 2: Mode SegmentedBar
        modeBar.Dock = DockStyle.Fill;
        modeBar.Margin = new(0, 2, 0, 8);
        modeBar.SelectedIndexChanged += (_, _) =>
        {
            if (!suppressModeEvent && modeBar.SelectedIndex >= 0)
                onSetMode((Mode)modeBar.SelectedIndex);
        };
        root.Controls.Add(modeBar, 0, 2);

        // Row 3: Quick Connections List
        connectionList.Margin = new(0, 0, 0, 8);
        connectionList.AdapterClicked += id =>
        {
            if (armed && !paused) onSwitchAdapter(id);
            else { HideImmediate(); onOpenDashboard(); }
        };
        root.Controls.Add(connectionList, 0, 3);

        // Row 4: Footer Quick Actions (5 balanced columns, zero clipping)
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = new(0), Padding = new(0, 4, 0, 0) };
        footer.ColumnStyles.Add(new(SizeType.Percent, 24));
        footer.ColumnStyles.Add(new(SizeType.Percent, 19));
        footer.ColumnStyles.Add(new(SizeType.Percent, 18));
        footer.ColumnStyles.Add(new(SizeType.Percent, 22));
        footer.ColumnStyles.Add(new(SizeType.Percent, 17));
        foreach (var btn in new[] { armButton, pauseButton, diagButton, settingsButton, exitButton })
        {
            btn.Dock = DockStyle.Fill;
            btn.AutoSize = false;
            btn.Padding = new(4, 2, 4, 2);
            btn.Margin = new(0, 0, 5, 0);
        }
        exitButton.Margin = new(0);
        armButton.Click += (_, _) => { HideImmediate(); onEnableSwitching(); };
        pauseButton.Click += (_, _) => onTogglePause();
        diagButton.Click += (_, _) => { HideImmediate(); if (onOpenInsights is not null) onOpenInsights(); else onOpenDiagnostics(); };
        if (onOpenInsights is not null) diagButton.Text = Strings.T("Tools");
        settingsButton.Click += (_, _) => { HideImmediate(); onOpenSettings(); };
        exitButton.Click += (_, _) => { HideImmediate(); onExit(); };
        footer.Controls.Add(armButton, 0, 0);
        footer.Controls.Add(pauseButton, 1, 0);
        footer.Controls.Add(diagButton, 2, 0);
        footer.Controls.Add(settingsButton, 3, 0);
        footer.Controls.Add(exitButton, 4, 0);
        root.Controls.Add(footer, 0, 4);
    }

    internal void ApplyTheme(ThemePalette theme)
    {
        palette = theme;
        BackColor = theme.Canvas;
        ForeColor = theme.TextPrimary;
        brandBadge.ApplyTheme(theme);
        titleLabel.ForeColor = theme.TextPrimary;
        heroCard.ApplyTheme(theme);
        heroLayout.BackColor = theme.Surface;
        heroName.ForeColor = theme.TextPrimary;
        heroSub.ForeColor = theme.TextSecondary;
        heroMetrics.ForeColor = theme.AccentLight;
        miniSparkline.ApplyTheme(theme);
        modeBar.ApplyTheme(theme);
        connectionList.ApplyTheme(theme);
        foreach (var btn in new[] { openButton, quietButton, armButton, pauseButton, diagButton, settingsButton, exitButton })
            btn.ApplyTheme(theme);
        Invalidate(true);
    }

    internal void ApplyLocalization()
    {
        openButton.Text = Strings.T("Open ↗");
        quietButton.Text = Strings.T(quiet ? "Quiet ✓" : "Quiet");
        modeBar.SetLabels(Strings.T("Smart Auto"), Strings.T("Priority"), Strings.T("Manual"));
        armButton.Text = Strings.T(armed ? "✓ Active" : "Enable");
        pauseButton.Text = Strings.T(paused ? "Resume" : "Pause");
        diagButton.Text = Strings.T(onOpenInsights is not null ? "Tools" : "Diag");
        settingsButton.Text = Strings.T("Settings");
        exitButton.Text = Strings.T("Exit");
        miniSparkline.RefreshLocalization();
        connectionList.Invalidate();
        Invalidate(true);
    }

    internal void UpdateState(MonitorSnapshot? snap, Mode mode, bool isArmed, bool isPaused, bool recoveryPending, bool isQuiet = false)
    {
        snapshot = snap;
        armed = isArmed;
        paused = isPaused;
        quiet = isQuiet;
        quietButton.Text = Strings.T(quiet ? "Quiet ✓" : "Quiet");
        quietButton.Variant = quiet ? ButtonVariant.Default : ButtonVariant.Ghost;
        openButton.Text = Strings.T("Open ↗");
        diagButton.Text = Strings.T(onOpenInsights is not null ? "Tools" : "Diag");
        settingsButton.Text = Strings.T("Settings");
        exitButton.Text = Strings.T("Exit");

        suppressModeEvent = true;
        modeBar.SelectedIndex = (int)mode;
        suppressModeEvent = false;

        if (isPaused) statePill.SetState(Strings.T("Paused"), palette.TextSecondary, palette.SurfaceAlt, pulse: false);
        else if (recoveryPending && !isArmed) statePill.SetState(Strings.T("Recovery"), palette.Warning, palette.WarningSoft, pulse: true);
        else if (isArmed) statePill.SetState(Strings.T("Active"), palette.Success, palette.SuccessSoft, pulse: true);
        else statePill.SetState(Strings.T("Monitor"), palette.Accent, palette.AccentSoft, pulse: false);

        armButton.Enabled = !isArmed;
        armButton.Text = Strings.T(isArmed ? "✓ Active" : "Enable");
        armButton.Variant = isArmed ? ButtonVariant.Success : ButtonVariant.Primary;
        pauseButton.Text = Strings.T(isPaused ? "Resume" : "Pause");

        var active = snap?.Networks.FirstOrDefault(n => n.Adapter.Id == snap.Active);
        var q = isPaused ? null : active?.Quality;
        heroName.Text = active is null ? Strings.T("No active connection") : displayName(active.Adapter);
        var overlayText = snap?.Overlay == true ? (snap.OverlayManaged ? $"  •  {Strings.T("Proxy/TUN Managed")}" : $"  •  {Strings.T("Unmanaged Overlay")}") : "";
        var activeHealthKey = isPaused ? "Paused" : q?.Status.ToString() ?? "Unknown";
        heroSub.Text = active is null
            ? (snap?.RouteStatus ?? Strings.T("Scanning interfaces…"))
            : $"{Strings.T(active.Adapter.Kind)}  •  {Strings.T(activeHealthKey)}{overlayText}";
        var scoreStr = q?.State.Score?.ToString() ?? "—";
        var latStr = q?.Latency is { } ms ? $"{ms:0.#} ms" : "—";
        var trafficStr = active?.Traffic is { } tr ? $"↓ {TrafficFormat.Rate(tr.RxBytesPerSec)}  ↑ {TrafficFormat.Rate(tr.TxBytesPerSec)}" :
            (q?.Mbps is { } mbps ? $"{mbps:0.#} Mb/s" : "—");
        heroMetrics.Text = Strings.F("Score {0}  •  {1}  •  {2}", scoreStr, latStr, trafficStr);
        miniSparkline.SetSamples(active is null ? "" : displayName(active.Adapter), active?.LatencyHistory ?? []);

        var rows = snap?.Networks
            .Where(n => n.Adapter.Up || n.Adapter.Id == snap.Active)
            .Select(n =>
            {
                var hKey = isExcluded(n.Adapter.Id) ? "Excluded" : isPaused ? "Paused" : !n.Adapter.Up ? "Offline" : n.Quality?.Status.ToString() ?? "Unknown";
                return new ConnectionListControl.Item(
                    n.Adapter.Id,
                    displayName(n.Adapter),
                    n.Adapter.Kind,
                    Strings.T(n.Adapter.Kind),
                    n.Adapter.Id == snap.Active,
                    n.Adapter.Eligible && !isExcluded(n.Adapter.Id),
                    hKey,
                    Strings.T(hKey),
                    isPaused ? null : n.Quality?.State.Score,
                    isPaused ? null : n.Quality?.Latency);
            }).ToArray() ?? [];
        connectionList.SetItems(rows, isArmed && !isPaused);
    }

    internal void ToggleNearTray()
    {
        if (Visible && !hiding) { DismissAnimated(); return; }
        // Prevent the classic Windows tray re-open glitch when clicking the tray icon to dismiss.
        if (lastDeactivatedTicks != 0 && Stopwatch.GetElapsedTime(lastDeactivatedTicks).TotalMilliseconds < 250)
            return;
        ShowNearTray();
    }

    internal void ShowNearTray()
    {
        hiding = false;
        UiAnimator.Cancel(slideAnimKey);
        var cursor = Cursor.Position;
        var area = Screen.FromPoint(cursor).WorkingArea;
        var pad = ThemePalette.Scale(this, 12);
        var clampedW = Math.Min(ThemePalette.Scale(this, 420), Math.Max(320, area.Width - pad * 2));
        var clampedH = Math.Min(ThemePalette.Scale(this, 536), Math.Max(400, area.Height - pad * 2));
        if (ClientSize.Width != clampedW || ClientSize.Height != clampedH)
            ClientSize = new Size(clampedW, clampedH);
        var targetX = Math.Clamp(cursor.X - Width / 2, area.Left + pad, Math.Max(area.Left + pad, area.Right - Width - pad));
        var targetY = area.Bottom - Height - pad;
        if (cursor.Y < area.Top + area.Height / 3) targetY = area.Top + pad;

        var startY = targetY + ThemePalette.Scale(this, 14);
        Location = new Point(targetX, startY);
        Opacity = 0;
        Show();
        Activate();
        ThemePalette.ApplyRoundedCorners(Handle);

        UiAnimator.Run(slideAnimKey, 180, t =>
        {
            if (IsDisposed) return;
            Location = new Point(targetX, (int)Math.Round(UiAnimator.Lerp(startY, targetY, t)));
            Opacity = t;
        }, () =>
        {
            if (!IsDisposed) { Location = new Point(targetX, targetY); Opacity = 1; }
        });
    }

    internal void DismissAnimated()
    {
        if (!Visible || hiding) return;
        hiding = true;
        var startOp = (float)Opacity;
        UiAnimator.Run(slideAnimKey, 110, t =>
        {
            if (IsDisposed) return;
            Opacity = Math.Max(0, startOp * (1f - t));
        }, () =>
        {
            hiding = false;
            if (!IsDisposed) Hide();
        });
    }

    internal void HideImmediate()
    {
        hiding = false;
        UiAnimator.Cancel(slideAnimKey);
        if (Visible) Hide();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiAnimator.Cancel(slideAnimKey);
            titleFont.Dispose();
            heroNameFont.Dispose();
            heroSubFont.Dispose();
            heroMetricsFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class ConnectionListControl : Control
    {
        internal sealed record Item(string Id, string Name, string Kind, string KindLabel, bool Active, bool Switchable, string HealthKey, string HealthLabel, int? Score, double? Latency);

        private ThemePalette palette = ThemePalette.DarkTheme;
        private Item[] items = [];
        private bool canSwitchNow;
        private int hoveredIndex = -1;
        private int scrollOffset;
        private readonly Font nameFont = new("Segoe UI Semibold", 9f);
        private readonly Font subFont = new("Segoe UI", 8f);
        private readonly Font metricFont = new("Segoe UI Semibold", 8.5f);

        internal event Action<string>? AdapterClicked;

        internal ConnectionListControl()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        internal void ApplyTheme(ThemePalette theme) { palette = theme; Invalidate(); }

        internal void SetItems(Item[] next, bool switchingEnabled)
        {
            items = next;
            canSwitchNow = switchingEnabled;
            ClampScroll();
            Invalidate();
        }

        private int RowHeight => ThemePalette.Scale(this, 50);
        private int RowGap => ThemePalette.Scale(this, 6);
        private int MaxVisible => Math.Max(1, Height / (RowHeight + RowGap));

        private void ClampScroll()
        {
            var maxScroll = Math.Max(0, items.Length - MaxVisible);
            scrollOffset = Math.Clamp(scrollOffset, 0, maxScroll);
        }

        private Rectangle RowRect(int visibleSlot)
        {
            var scrollPad = items.Length > MaxVisible ? ThemePalette.Scale(this, 8) : 0;
            return new Rectangle(0, visibleSlot * (RowHeight + RowGap), Math.Max(10, Width - 1 - scrollPad), RowHeight);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (items.Length > MaxVisible)
            {
                scrollOffset += e.Delta > 0 ? -1 : 1;
                ClampScroll();
                Invalidate();
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var hit = -1;
            var count = Math.Min(MaxVisible, items.Length - scrollOffset);
            for (var slot = 0; slot < count; slot++)
                if (RowRect(slot).Contains(e.Location)) { hit = scrollOffset + slot; break; }
            if (hit != hoveredIndex) { hoveredIndex = hit; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hoveredIndex != -1) { hoveredIndex = -1; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                var count = Math.Min(MaxVisible, items.Length - scrollOffset);
                for (var slot = 0; slot < count; slot++)
                {
                    var idx = scrollOffset + slot;
                    if (RowRect(slot).Contains(e.Location) && items[idx].Switchable && !items[idx].Active)
                    {
                        AdapterClicked?.Invoke(items[idx].Id);
                        break;
                    }
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(palette.Canvas);

            if (items.Length == 0)
            {
                TextRenderer.DrawText(g, Strings.T("No physical connections detected."), subFont, ClientRectangle, palette.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            ClampScroll();
            var visibleCount = Math.Min(MaxVisible, items.Length - scrollOffset);
            for (var slot = 0; slot < visibleCount; slot++)
            {
                var i = scrollOffset + slot;
                var item = items[i];
                var rect = RowRect(slot);
                var hovered = i == hoveredIndex;
                using var path = UiDraw.RoundedRect(rect, ThemePalette.Scale(this, 8));
                var bg = item.Active ? palette.SelectionBack : hovered ? palette.SurfaceHover : palette.Surface;
                var border = item.Active ? palette.Accent : hovered ? palette.BorderHover : palette.Border;
                using var fill = new SolidBrush(bg);
                using var pen = new Pen(border, 1f);
                g.FillPath(fill, path);
                g.DrawPath(pen, path);

                if (item.Active)
                {
                    using var bar = UiDraw.RoundedRect(new Rectangle(rect.X + 1, rect.Y + 8, 3, rect.Height - 16), 2);
                    using var barBrush = new SolidBrush(palette.AccentLight);
                    g.FillPath(barBrush, bar);
                }

                var iconDim = ThemePalette.Scale(this, 30);
                var iconRect = new Rectangle(rect.X + ThemePalette.Scale(this, 10), rect.Y + (rect.Height - iconDim) / 2, iconDim, iconDim);
                var iconTint = UiDraw.AdapterTint(item.Kind, palette, item.HealthKey != "Offline");
                UiDraw.DrawAdapterTile(g, iconRect, item.Kind, iconTint, palette, hero: item.Active);

                var rightW = ThemePalette.Scale(this, 92);
                var textX = iconRect.Right + ThemePalette.Scale(this, 10);
                var textW = Math.Max(30, rect.Right - textX - rightW - 8);
                var nameRect = new Rectangle(textX, rect.Y + 4, textW, rect.Height / 2);
                var subRect = new Rectangle(textX, rect.Y + rect.Height / 2, textW, rect.Height / 2 - 4);
                TextRenderer.DrawText(g, item.Name, nameFont, nameRect, palette.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, $"{item.KindLabel}  •  {item.HealthLabel}", subFont, subRect, palette.TextSecondary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                var healthColor = item.HealthKey is "Excellent" or "Good" ? palette.Success :
                    item.HealthKey is "Fair" or "Recovering" ? palette.Warning :
                    item.HealthKey is "Poor" or "Offline" ? palette.Danger : palette.TextMuted;
                var showCue = hovered && item.Switchable && !item.Active;
                var rightText = showCue ? Strings.T(canSwitchNow ? "Switch →" : "Open ↗") : (item.Latency is { } ms ? $"{ms:0} ms" : item.HealthLabel);
                var rightColor = showCue ? palette.AccentLight : healthColor;
                var rightRect = new Rectangle(rect.Right - rightW - 8, rect.Y + 4, rightW, rect.Height / 2);
                TextRenderer.DrawText(g, rightText, metricFont, rightRect, rightColor,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                var scoreText = item.Score is { } s ? Strings.F("Score {0}", s) : (item.Active ? Strings.T("Active") : "—");
                var scoreRect = new Rectangle(rect.Right - rightW - 8, rect.Y + rect.Height / 2, rightW, rect.Height / 2 - 4);
                TextRenderer.DrawText(g, scoreText, subFont, scoreRect, palette.TextSecondary,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            // Slim scrollbar thumb when > MaxVisible adapters
            if (items.Length > MaxVisible && Height > 24)
            {
                var trackH = Math.Max(16, Height - 4);
                var thumbH = Math.Max(18, trackH * MaxVisible / items.Length);
                var maxScroll = Math.Max(1, items.Length - MaxVisible);
                var thumbY = 2 + (trackH - thumbH) * scrollOffset / maxScroll;
                var thumbRect = new Rectangle(Width - 5, thumbY, 4, thumbH);
                using var thumbPath = UiDraw.RoundedRect(thumbRect, 2);
                using var thumbBrush = new SolidBrush(palette.BorderHover);
                g.FillPath(thumbBrush, thumbPath);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { nameFont.Dispose(); subFont.Dispose(); metricFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
