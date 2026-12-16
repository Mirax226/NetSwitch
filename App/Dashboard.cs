using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net.Sockets;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed record SwitchEvent(DateTimeOffset At, string Connection, string Outcome);

internal sealed class Dashboard : Form
{
    private readonly WindowsNetwork windows = new();
    private readonly RouteTransaction routing;
    private readonly SwitchPolicy policy = new();
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 250 };
    private readonly NotifyIcon tray = new() { Visible = true, Text = "NetSwitch" };
    private readonly ToolTip tips = new() { AutoPopDelay = 5000, InitialDelay = 400 };
    private readonly Dictionary<string, Icon> indicators;
    private readonly Icon? appIcon;
    private TrayFlyout? flyout;
    private MiniWidget? miniWidget;
    private readonly HashSet<string> capNotified = new(StringComparer.Ordinal);
    private bool showMiniWidget;
    private int? savedWidgetX, savedWidgetY;

    private readonly BrandBadge brandBadge = new();
    private readonly Label heading = new() { AutoSize = true, Text = "NetSwitch" };
    private readonly Label versionTag = new()
    {
        AutoSize = true,
        Text = typeof(Dashboard).Assembly.GetName().Version is { } v ? $"v{v.Major}.{v.Minor}" : "v1.2"
    };
    private readonly StatusPill statePill = new();
    private readonly StatusPill overlayPill = new() { Visible = false };

    private readonly AlertBanner alertBanner = new();
    private readonly TableLayoutPanel kpiStrip = new() { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 10) };
    private readonly MetricCard activeCard = new("Active Connection");
    private readonly MetricCard scoreCard = new("Quality Score");
    private readonly MetricCard latencyCard = new("Latency & Jitter");
    private readonly MetricCard throughputCard = new("Loss & Speed");
    private readonly LatencySparkline sparkline = new();

    private readonly CardPanel gridCard = new() { Dock = DockStyle.Fill, Padding = new(10, 8, 10, 8), Margin = new(0, 0, 0, 8) };
    private readonly SmoothGrid grid = new() { Dock = DockStyle.Fill };
    private readonly ContextMenuStrip gridMenu = new();

    private readonly SegmentedBar modeBar = new("Smart Auto", "Priority", "Manual");
    private readonly RoundedButton checkNowButton = new() { Text = "Check Now" };
    private readonly RoundedButton toggle = new() { Text = "Pause" };
    private readonly RoundedButton armButton = new() { Text = "Enable Switching", Variant = ButtonVariant.Primary };
    private readonly RoundedButton restoreButton = new() { Text = "Restore Defaults" };
    private readonly RoundedButton diagnosticsButton = new() { Text = "Diagnostics" };
    private readonly RoundedButton historyButton = new() { Text = "History" };
    private readonly RoundedButton settingsButton = new() { Text = "Settings" };

    private readonly RoundedButton moveUpButton = new() { Text = "↑ Move Up" };
    private readonly RoundedButton moveDownButton = new() { Text = "↓ Move Down" };
    private readonly RoundedButton manualButton = new() { Text = "Use Manually" };
    private readonly RoundedButton testSpeedButton = new() { Text = "Test Speed" };
    private readonly RoundedButton renameButton = new() { Text = "Rename" };
    private readonly RoundedButton excludeButton = new() { Text = "Exclude" };
    private readonly RoundedButton speedButton = new() { Text = "Disable Speed" };
    private readonly RoundedButton inspectButton = new() { Text = "Inspect & Diagnose" };

    private readonly CardPanel footerCard = new() { Dock = DockStyle.Fill, Padding = new(12, 6, 12, 6), Margin = new(0) };
    private readonly Label notice = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label countdownLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };

    private TableLayoutPanel rootLayout = null!;
    private bool compactKpiMode;

    private readonly Font titleFont = new("Segoe UI Bold", 16.5f, FontStyle.Bold);
    private readonly Font versionFont = new("Segoe UI Semibold", 8.25f);
    private readonly Font gridHeaderFont = new("Segoe UI Semibold", 9f);
    private readonly Font gridBoldFont = new("Segoe UI Semibold", 9.25f);
    private readonly Font gridSubFont = new("Segoe UI", 8f);
    private readonly Font badgeFont = new("Segoe UI Semibold", 8.25f);

    private ToolStripMenuItem trayActive = null!;
    private ToolStripMenuItem traySwitchTo = null!;
    private ToolStripMenuItem trayNextBest = null!;
    private ToolStripMenuItem trayWidget = null!;
    private ToolStripMenuItem trayToggle = null!;
    private readonly Dictionary<Mode, ToolStripMenuItem> trayModes = [];
    private readonly List<SwitchEvent> events;
    private readonly bool startInTray;
    private readonly Soak? soak;
    private Monitoring monitor;
    private Settings settings;
    private ThemePalette palette = ThemePalette.DarkTheme;
    private MonitorSnapshot? snapshot;
    private CancellationTokenSource? activeCycle;
    private Task? cycle;
    private Task<bool>? manualSwitch;
    private DateTimeOffset next = DateTimeOffset.UtcNow;
    private DateTimeOffset? lastSwitch;
    private DateTimeOffset nextRetry;
    private string? lastManualAlert;
    private string lastTrayMenuSignature = "";
    private string status = "";
    private bool armed, paused, exiting, rendered, busy, speedTesting, manualAlert, currentDark;

    internal Dashboard(bool startInTray, bool arm, bool restore, Soak? soak)
    {
        this.startInTray = startInTray;
        this.soak = soak;
        routing = new(windows, Preferences.Journal);
        monitor = new(windows);
        try { settings = soak is null ? Preferences.Validate(JsonFile.Read<Settings>(Preferences.Config) ?? new()) : new(); }
        catch (Exception error) { settings = new() { SpeedEnabled = false }; status = $"Settings could not be loaded. {error.Message}"; }
        try { events = soak is null ? JsonFile.Read<List<SwitchEvent>>(Preferences.History) ?? [] : []; }
        catch (Exception error) { events = []; status = $"History could not be loaded. {error.Message}"; }

        appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon = appIcon;
        indicators = new Dictionary<string, Icon>
        {
            ["Off"] = Indicator(Color.FromArgb(119, 130, 148)),
            ["Healthy"] = Indicator(Color.FromArgb(16, 185, 129)),
            ["Degraded"] = Indicator(Color.FromArgb(245, 158, 11)),
            ["Offline"] = Indicator(Color.FromArgb(239, 68, 68))
        };
        tray.Icon = indicators["Off"];
        Build();
        SetMode(settings.Mode, save: false);
        Theme();
        lastSwitch = events.LastOrDefault(item => item.Outcome.StartsWith("Switched", StringComparison.OrdinalIgnoreCase))?.At;

        if (soak is null && routing.RecoveryPending)
        {
            if (Program.Elevated) TryRestore();
            else status = "Recovery pending. Use Restore Defaults to complete it with Administrator access.";
        }
        else if (restore) status = "No saved routing changes to restore.";
        if (arm && Program.Elevated && !routing.RecoveryPending && !restore) armed = true;
        UpdateControlsState();
        DrawSummary();
        clock.Tick += (_, _) => Tick();
        clock.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, currentDark);
        if (Program.WakeMessage != 0)
            _ = ChangeWindowMessageFilterEx(Handle, Program.WakeMessage, 1 /* MSGFLT_ALLOW */, IntPtr.Zero);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyMetricsForDpi();
        ApplyResponsiveLayout();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (rootLayout is not null) ApplyResponsiveLayout();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (startInTray) Hide();
        else Bounds = ThemePalette.ClampToScreen(Bounds);
        soak?.Ready(tray.Visible && tray.Icon is not null, tray.ContextMenuStrip?.Items.Count ?? 0);
    }

    protected override bool ShowWithoutActivation => startInTray;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F5: CheckNow(); return true;
            case Keys.Control | Keys.D: ShowDiagnostics(Selected()?.Adapter.Id); return true;
            case Keys.Control | Keys.H: ShowHistory(); return true;
            case Keys.Control | Keys.Oemcomma: EditSettings(); return true;
            case Keys.Control | Keys.N: SwitchNextBest(); return true;
            case Keys.Control | Keys.M: ToggleMiniWidget(); return true;
            case Keys.Alt | Keys.Up: MovePriority(-1); return true;
            case Keys.Alt | Keys.Down: MovePriority(1); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Build()
    {
        Text = "NetSwitch";
        Font = new("Segoe UI", 9.25f);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ThemePalette.FitToScreen(this, 1220, 700, 820, 540);
        if (soak is null)
        {
            try
            {
                if (JsonFile.Read<UiStateData>(Preferences.UiState) is { Width: >= 820, Height: >= 540 } saved)
                {
                    var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                    ClientSize = new Size(Math.Min(saved.Width, Math.Max(820, area.Width - 24)),
                        Math.Min(saved.Height, Math.Max(540, area.Height - 24)));
                    if (saved.Maximized) WindowState = FormWindowState.Maximized;
                    showMiniWidget = saved.ShowMiniWidget;
                    savedWidgetX = saved.WidgetX;
                    savedWidgetY = saved.WidgetY;
                }
            }
            catch { }
        }

        rootLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16, 12, 16, 12), ColumnCount = 1, RowCount = 7 };
        rootLayout.RowStyles.Add(new(SizeType.Absolute, 44));   // 0: Header
        rootLayout.RowStyles.Add(new(SizeType.Absolute, 42));   // 1: Mode & Switching Controls Bar
        rootLayout.RowStyles.Add(new(SizeType.AutoSize));       // 2: Contextual Alert Banner
        rootLayout.RowStyles.Add(new(SizeType.Absolute, 108));  // 3: Hero KPI Strip + Sparkline
        rootLayout.RowStyles.Add(new(SizeType.Percent, 100));   // 4: Connections Grid Card
        rootLayout.RowStyles.Add(new(SizeType.AutoSize));       // 5: Adapter Actions Bar (wraps cleanly)
        rootLayout.RowStyles.Add(new(SizeType.Absolute, 40));   // 6: Footer Status Card
        Controls.Add(rootLayout);

        // Row 0: Brand + Status Pills + Utility buttons
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0, 0, 0, 4) };
        header.ColumnStyles.Add(new(SizeType.Percent, 64));
        header.ColumnStyles.Add(new(SizeType.Percent, 36));

        var brand = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new(0), Padding = new(0, 2, 0, 0) };
        brandBadge.Margin = new(0, 2, 10, 0);
        heading.Font = titleFont;
        heading.Margin = new(0, 1, 6, 0);
        versionTag.Font = versionFont;
        versionTag.Margin = new(0, 11, 10, 0);
        statePill.Margin = new(0, 5, 8, 0);
        overlayPill.Margin = new(0, 5, 8, 0);
        brand.Controls.AddRange([brandBadge, heading, versionTag, statePill, overlayPill]);
        header.Controls.Add(brand, 0, 0);

        var utilActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new(0, 3, 0, 0), Margin = new(0)
        };
        settingsButton.Click += (_, _) => EditSettings();
        historyButton.Click += (_, _) => ShowHistory();
        diagnosticsButton.Click += (_, _) => ShowDiagnostics(Selected()?.Adapter.Id);
        tips.SetToolTip(diagnosticsButton, "Inspect live HTTPS probes, routes, and recommendations (Ctrl+D)");
        tips.SetToolTip(historyButton, "View switch history and reasons (Ctrl+H)");
        tips.SetToolTip(settingsButton, "Configure presets, thresholds, and appearance (Ctrl+,)");
        foreach (Control ctrl in new Control[] { settingsButton, historyButton, diagnosticsButton })
        {
            ctrl.Margin = new(8, 0, 0, 0);
            utilActions.Controls.Add(ctrl);
        }
        header.Controls.Add(utilActions, 1, 0);
        rootLayout.Controls.Add(header, 0, 0);

        // Row 1: Mode & Switching Controls Bar
        var controlBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0, 0, 0, 6) };
        controlBar.ColumnStyles.Add(new(SizeType.Percent, 58));
        controlBar.ColumnStyles.Add(new(SizeType.Percent, 42));

        var leftControls = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new(0, 2, 0, 0), Margin = new(0) };
        modeBar.SelectedIndexChanged += (_, _) => { if (modeBar.SelectedIndex >= 0) SetMode((Mode)modeBar.SelectedIndex); };
        modeBar.Margin = new(0, 1, 8, 0);
        checkNowButton.Click += (_, _) => CheckNow();
        checkNowButton.Margin = new(0, 1, 8, 0);
        toggle.Click += (_, _) => TogglePause();
        toggle.Margin = new(0, 1, 8, 0);
        tips.SetToolTip(checkNowButton, "Run an immediate probe cycle now (F5)");
        tips.SetToolTip(toggle, "Pause or resume background connection monitoring");
        leftControls.Controls.AddRange([modeBar, checkNowButton, toggle]);
        controlBar.Controls.Add(leftControls, 0, 0);

        var rightControls = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new(0, 2, 0, 0), Margin = new(0)
        };
        restoreButton.Click += (_, _) => Restore();
        restoreButton.Margin = new(8, 1, 0, 0);
        armButton.Click += (_, _) => EnableSwitching();
        armButton.Margin = new(8, 1, 0, 0);
        tips.SetToolTip(armButton, "Approve Administrator access to let NetSwitch manage Windows routing metrics");
        tips.SetToolTip(restoreButton, "Restore original Windows route & interface metrics and disable switching");
        rightControls.Controls.AddRange([restoreButton, armButton]);
        controlBar.Controls.Add(rightControls, 1, 0);
        rootLayout.Controls.Add(controlBar, 0, 1);

        // Row 2: Contextual Alert Banner
        alertBanner.Height = ThemePalette.Scale(this, 42);
        alertBanner.Margin = new(0, 0, 0, 8);
        rootLayout.Controls.Add(alertBanner, 0, 2);

        // Row 3: Hero KPI Strip + Sparkline (responsive 1-row or 2-row)
        rootLayout.Controls.Add(kpiStrip, 0, 3);
        ApplyResponsiveLayout(force: true);

        // Row 4: Connections Grid inside CardPanel
        foreach (var column in new (string Name, float Width, DataGridViewContentAlignment Align)[]
        {
            ("Network", 168, DataGridViewContentAlignment.MiddleLeft),
            ("Type", 88, DataGridViewContentAlignment.MiddleLeft),
            ("Health", 82, DataGridViewContentAlignment.MiddleCenter),
            ("Score", 62, DataGridViewContentAlignment.MiddleCenter),
            ("Latency", 64, DataGridViewContentAlignment.MiddleRight),
            ("Probe loss", 68, DataGridViewContentAlignment.MiddleRight),
            ("Jitter", 56, DataGridViewContentAlignment.MiddleRight),
            ("Speed", 66, DataGridViewContentAlignment.MiddleRight),
            ("Traffic", 112, DataGridViewContentAlignment.MiddleRight),
            ("Priority", 48, DataGridViewContentAlignment.MiddleCenter),
            ("Route", 74, DataGridViewContentAlignment.MiddleCenter)
        })
        {
            var index = grid.Columns.Add(column.Name, column.Name);
            var col = grid.Columns[index];
            col.FillWeight = column.Width;
            col.SortMode = DataGridViewColumnSortMode.NotSortable;
            col.DefaultCellStyle.Alignment = column.Align;
            col.HeaderCell.Style.Alignment = column.Align;
        }
        grid.EmptyMessage = "Scanning physical network interfaces…";
        grid.CellPainting += PaintGridCell;
        grid.CellDoubleClick += (_, args) => { if (args.RowIndex >= 0) ShowDiagnostics(Selected()?.Adapter.Id); };
        grid.SelectionChanged += (_, _) => { UpdateControlsState(); UpdateSparkline(); };
        grid.CellMouseDown += (_, args) =>
        {
            if (args.Button == MouseButtons.Right && args.RowIndex >= 0)
            {
                grid.ClearSelection();
                grid.Rows[args.RowIndex].Selected = true;
                grid.CurrentCell = grid.Rows[args.RowIndex].Cells[0];
            }
        };

        gridMenu.Items.Add("Use Manually", null, (_, _) => Manual());
        gridMenu.Items.Add("Run Speed Test Now", null, (_, _) => RunSpeedNow());
        gridMenu.Items.Add("Check Public IP", null, (_, _) => CheckSelectedPublicIp());
        gridMenu.Items.Add("Inspect & Diagnose", null, (_, _) => ShowDiagnostics(Selected()?.Adapter.Id));
        gridMenu.Items.Add(new ToolStripSeparator());
        gridMenu.Items.Add("Move Up in Priority", null, (_, _) => MovePriority(-1));
        gridMenu.Items.Add("Move Down in Priority", null, (_, _) => MovePriority(1));
        gridMenu.Items.Add(new ToolStripSeparator());
        gridMenu.Items.Add("Rename…", null, (_, _) => Rename());
        gridMenu.Items.Add("Set Data Cap (MB)…", null, (_, _) => SetDataCap());
        gridMenu.Items.Add("Exclude / Include", null, (_, _) => ChangeAdapter(options => options with { Excluded = !options.Excluded }));
        gridMenu.Items.Add("Toggle Speed Test", null, (_, _) => ChangeAdapter(options => options with { DisableSpeed = !options.DisableSpeed }));
        grid.ContextMenuStrip = gridMenu;

        gridCard.Controls.Add(grid);
        rootLayout.Controls.Add(gridCard, 0, 4);

        // Row 5: Adapter action toolbar (wraps cleanly on narrow/high-DPI screens)
        var adapterActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new(0, 2, 0, 4), Margin = new(0)
        };
        moveUpButton.Click += (_, _) => MovePriority(-1);
        moveDownButton.Click += (_, _) => MovePriority(1);
        manualButton.Click += (_, _) => Manual();
        testSpeedButton.Click += (_, _) => RunSpeedNow();
        renameButton.Click += (_, _) => Rename();
        excludeButton.Click += (_, _) => ChangeAdapter(options => options with { Excluded = !options.Excluded });
        speedButton.Click += (_, _) => ChangeAdapter(options => options with { DisableSpeed = !options.DisableSpeed });
        inspectButton.Click += (_, _) => ShowDiagnostics(Selected()?.Adapter.Id);
        tips.SetToolTip(moveUpButton, "Move selected connection higher in Priority order (Alt+Up)");
        tips.SetToolTip(moveDownButton, "Move selected connection lower in Priority order (Alt+Down)");
        tips.SetToolTip(manualButton, "Switch immediately to this connection (requires Switching enabled)");
        tips.SetToolTip(testSpeedButton, "Run an immediate download speed test on the selected connection");
        foreach (var btn in new[] { moveUpButton, moveDownButton, manualButton, testSpeedButton, renameButton, excludeButton, speedButton, inspectButton })
        {
            btn.Margin = new(0, 2, 8, 2);
            adapterActions.Controls.Add(btn);
        }
        rootLayout.Controls.Add(adapterActions, 0, 5);

        // Row 6: Footer status card
        var footerLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0), BackColor = Color.Transparent };
        footerLayout.ColumnStyles.Add(new(SizeType.Percent, 100));
        footerLayout.ColumnStyles.Add(new(SizeType.AutoSize));
        notice.Font = new("Segoe UI", 8.5f);
        notice.BackColor = Color.Transparent;
        countdownLabel.Font = new("Segoe UI Semibold", 8.5f);
        countdownLabel.BackColor = Color.Transparent;
        countdownLabel.AutoSize = true;
        countdownLabel.Margin = new(12, 4, 0, 0);
        footerLayout.Controls.Add(notice, 0, 0);
        footerLayout.Controls.Add(countdownLabel, 1, 0);
        footerCard.Controls.Add(footerLayout);
        rootLayout.Controls.Add(footerCard, 0, 6);

        // Tray context menu (preserving WindowsTests contract: "Restore Original Settings" and last item "Exit")
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Quick Panel", null, (_, _) => EnsureFlyout().ShowNearTray());
        menu.Items.Add("Open NetSwitch", null, (_, _) => { flyout?.HideImmediate(); Open(); });
        trayActive = new ToolStripMenuItem("Active Connection: —") { Enabled = false };
        menu.Items.Add(trayActive);
        traySwitchTo = new ToolStripMenuItem("Switch To");
        traySwitchTo.DropDownItems.Add(new ToolStripMenuItem("Waiting for scan…") { Enabled = false });
        menu.Items.Add(traySwitchTo);
        trayNextBest = new ToolStripMenuItem("Switch to Next Best", null, (_, _) => SwitchNextBest()) { Enabled = false };
        menu.Items.Add(trayNextBest);
        trayWidget = new ToolStripMenuItem("Floating Mini Widget", null, (_, _) => ToggleMiniWidget()) { Checked = showMiniWidget };
        menu.Items.Add(trayWidget);
        menu.Items.Add(new ToolStripSeparator());
        foreach (var mode in Enum.GetValues<Mode>())
        {
            var item = new ToolStripMenuItem(ModeName(mode), null, (_, _) => SetMode(mode));
            trayModes.Add(mode, item);
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        trayToggle = new ToolStripMenuItem("Pause", null, (_, _) => TogglePause());
        menu.Items.Add(trayToggle);
        menu.Items.Add("Diagnostics", null, (_, _) => { Open(); ShowDiagnostics(Selected()?.Adapter.Id); });
        menu.Items.Add("Restore Original Settings", null, (_, _) => Restore());
        menu.Items.Add("Exit", null, (_, _) => Exit());
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left) EnsureFlyout().ToggleNearTray();
        };
        tray.DoubleClick += (_, _) => { flyout?.HideImmediate(); Open(); };

        ApplyMetricsForDpi();
        if (showMiniWidget && soak is null) SetMiniWidgetVisible(true);
    }

    private TrayFlyout EnsureFlyout()
    {
        if (flyout is null || flyout.IsDisposed)
        {
            flyout = new TrayFlyout(
                DisplayName,
                Excluded,
                Open,
                mode => SetMode(mode),
                SwitchFromTray,
                EnableSwitching,
                TogglePause,
                () => { Open(); ShowDiagnostics(Selected()?.Adapter.Id); },
                () => { Open(); EditSettings(); },
                Exit);
            flyout.ApplyTheme(palette);
            flyout.UpdateState(snapshot, settings.Mode, armed, paused, routing.RecoveryPending);
        }
        return flyout;
    }

    private void ApplyMetricsForDpi()
    {
        var rowH = ThemePalette.Scale(this, 48);
        grid.RowTemplate.Height = rowH;
        foreach (DataGridViewRow row in grid.Rows) row.Height = rowH;
        grid.ColumnHeadersHeight = ThemePalette.Scale(this, 36);
        rootLayout.RowStyles[0].Height = ThemePalette.Scale(this, 44);
        rootLayout.RowStyles[1].Height = ThemePalette.Scale(this, 42);
        alertBanner.Height = ThemePalette.Scale(this, 42);
        rootLayout.RowStyles[6].Height = ThemePalette.Scale(this, 40);
    }

    private void ApplyResponsiveLayout(bool force = false)
    {
        var logicalWidth = ClientSize.Width * 96.0 / Math.Max(96, DeviceDpi);
        var nextCompact = logicalWidth < 980;
        if (!force && nextCompact == compactKpiMode) return;
        compactKpiMode = nextCompact;

        kpiStrip.SuspendLayout();
        kpiStrip.Controls.Clear();
        kpiStrip.ColumnStyles.Clear();
        kpiStrip.RowStyles.Clear();

        if (compactKpiMode)
        {
            kpiStrip.ColumnCount = 4;
            kpiStrip.RowCount = 2;
            for (var i = 0; i < 4; i++) kpiStrip.ColumnStyles.Add(new(SizeType.Percent, 25));
            kpiStrip.RowStyles.Add(new(SizeType.Percent, 56));
            kpiStrip.RowStyles.Add(new(SizeType.Percent, 44));
            activeCard.Margin = new(0, 0, 8, 8);
            scoreCard.Margin = new(0, 0, 8, 8);
            latencyCard.Margin = new(0, 0, 8, 8);
            throughputCard.Margin = new(0, 0, 0, 8);
            sparkline.Margin = new(0);
            kpiStrip.Controls.Add(activeCard, 0, 0);
            kpiStrip.Controls.Add(scoreCard, 1, 0);
            kpiStrip.Controls.Add(latencyCard, 2, 0);
            kpiStrip.Controls.Add(throughputCard, 3, 0);
            kpiStrip.Controls.Add(sparkline, 0, 1);
            kpiStrip.SetColumnSpan(sparkline, 4);
            rootLayout.RowStyles[3].Height = ThemePalette.Scale(this, 178);
        }
        else
        {
            kpiStrip.ColumnCount = 5;
            kpiStrip.RowCount = 1;
            kpiStrip.ColumnStyles.Add(new(SizeType.Percent, 21));
            kpiStrip.ColumnStyles.Add(new(SizeType.Percent, 17));
            kpiStrip.ColumnStyles.Add(new(SizeType.Percent, 18));
            kpiStrip.ColumnStyles.Add(new(SizeType.Percent, 18));
            kpiStrip.ColumnStyles.Add(new(SizeType.Percent, 26));
            kpiStrip.RowStyles.Add(new(SizeType.Percent, 100));
            activeCard.Margin = new(0, 0, 8, 0);
            scoreCard.Margin = new(0, 0, 8, 0);
            latencyCard.Margin = new(0, 0, 8, 0);
            throughputCard.Margin = new(0, 0, 8, 0);
            sparkline.Margin = new(0);
            kpiStrip.Controls.Add(activeCard, 0, 0);
            kpiStrip.Controls.Add(scoreCard, 1, 0);
            kpiStrip.Controls.Add(latencyCard, 2, 0);
            kpiStrip.Controls.Add(throughputCard, 3, 0);
            kpiStrip.Controls.Add(sparkline, 4, 0);
            kpiStrip.SetColumnSpan(sparkline, 1);
            rootLayout.RowStyles[3].Height = ThemePalette.Scale(this, 108);
        }
        kpiStrip.ResumeLayout();
    }

    private void Tick()
    {
        if (exiting) return;
        if (soak?.Tick() == true) { Exit(); return; }
        DrawSummary();
        if (busy || cycle is { IsCompleted: false } || DateTimeOffset.UtcNow < next) return;
        cycle = RunCycle();
    }

    private async Task RunCycle()
    {
        using var cancellation = new CancellationTokenSource();
        activeCycle = cancellation;
        var readPaused = paused;
        var switchedThisCycle = false;
        if (!readPaused && Visible) gridCard.IsProbing = true;
        try
        {
            var options = settings.DeepCopy();
            var result = await Task.Run(() => monitor.Read(options, readPaused, cancellation.Token), cancellation.Token);
            if (cancellation.IsCancellationRequested || exiting) return;
            snapshot = result;
            soak?.Cycle(result.Networks.Length);
            if (readPaused == paused) Render();
            if (paused || readPaused || busy) return;

            var automatic = result.Networks.Where(item => !Excluded(item.Adapter.Id) &&
                (item.Adapter.Eligible || item.Adapter.Id == result.Active))
                .Select(item => item.Quality?.State ?? new NetworkState(item.Adapter.Id, null, 0,
                    item.Adapter.Up ? 0 : settings.OfflineCycles, 0, 0, false)).ToArray();
            if (settings.Mode == Mode.Manual)
            {
                var manualId = settings.ManualAdapterId ?? result.Active;
                var active = result.Networks.FirstOrDefault(item => item.Adapter.Id == manualId);
                var unhealthy = active is null || !active.Adapter.Up || active.Quality?.Status == Health.Offline ||
                    (settings.ManualAdapterId is not null && manualId != result.Active);
                if (unhealthy && (!manualAlert || lastManualAlert != manualId))
                {
                    manualAlert = true;
                    lastManualAlert = manualId;
                    tray.ShowBalloonTip(4500, "NetSwitch", "Windows is unable to use the selected manual connection.", ToolTipIcon.Warning);
                }
                if (!unhealthy) manualAlert = false;
            }
            if (!armed || (result.Overlay && !result.OverlayManaged) || DateTimeOffset.UtcNow < nextRetry || cancellation.IsCancellationRequested) return;
            var decision = policy.ChooseWithReason(settings, automatic, result.Active, DateTimeOffset.UtcNow, lastSwitch);
            if (decision.TargetId is not null)
                switchedThisCycle = await SwitchTo(decision.TargetId, decision.Reason, notify: settings.NotifyOnSwitch);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { status = error.Message; soak?.Error(error); }
        finally
        {
            gridCard.IsProbing = false;
            activeCycle = null;
            var delaySeconds = switchedThisCycle ? Math.Max(settings.IntervalSeconds, 8) : settings.IntervalSeconds;
            next = DateTimeOffset.UtcNow.AddSeconds(delaySeconds);
        }
    }

    private async Task<bool> SwitchTo(string id, string reason, bool notify = false)
    {
        if (busy || !armed || snapshot is null) return false;
        var target = snapshot.Networks.FirstOrDefault(item => item.Adapter.Id == id && item.Adapter.Eligible);
        if (target is null || Excluded(id)) return false;
        var families = new HashSet<int>();
        if (target.Quality?.IPv4 == true) families.Add(2);
        if (target.Quality?.IPv6 == true) families.Add(23);
        if (families.Count == 0) { status = "Wait for a successful direct HTTPS check on this connection."; return false; }
        var managed = snapshot.Networks.Where(item => item.Adapter.Eligible && !Excluded(item.Adapter.Id))
            .Select(item => item.Adapter.Id).ToHashSet(StringComparer.Ordinal);
        var destinations = Probes.Endpoints(settings).Where(endpoint => families.Contains((int)endpoint.Address.AddressFamily)).ToArray();
        var timeout = settings.TimeoutMs;
        var name = DisplayName(target.Adapter);
        busy = true;
        UpdateControlsState();
        try
        {
            var overlayManaged = snapshot.Overlay && snapshot.OverlayManaged;
            await Task.Run(() =>
            {
                var adapters = WindowsNetwork.Discover(windows.Read());
                if (!overlayManaged && destinations.Any(endpoint => WindowsNetwork.Best(endpoint.Address) is { } path &&
                    path.Index != target.Adapter.Index && !adapters.Any(adapter => adapter.Index == path.Index && managed.Contains(adapter.Id))))
                    throw new InvalidOperationException("An unmanaged route has precedence for a test destination.");
                routing.Switch(id, managed, families, () =>
                    Probes.VerifyDefault(target.Adapter, destinations, timeout, overlayManaged, windows).GetAwaiter().GetResult());
            });
            lastSwitch = DateTimeOffset.UtcNow;
            var outcome = string.IsNullOrWhiteSpace(reason) ? "Switched" : $"Switched — {reason}";
            status = $"Switched to {name} ({reason}).";
            Log(name, outcome);
            if (notify && soak is null)
                tray.ShowBalloonTip(3500, "NetSwitch", $"Switched to {name} ({reason})", ToolTipIcon.Info);
            if (snapshot is not null) snapshot = snapshot with { Active = id };
            Render();
            return true;
        }
        catch (Exception error)
        {
            nextRetry = DateTimeOffset.UtcNow.AddSeconds(Math.Max(10, settings.CooldownSeconds));
            status = $"Switch unsuccessful. {error.Message}";
            Log(name, status);
            try
            {
                var journal = JsonFile.Read<RouteJournal>(Preferences.Journal);
                if (journal is not null && (journal.Pending is not null || journal.PendingInterfaces is not null))
                    armed = false;
            }
            catch (Exception journalError)
            {
                status += $" Recovery read failed. {journalError.Message}";
                armed = false;
            }
            return false;
        }
        finally
        {
            busy = false;
            UpdateControlsState();
        }
    }

    private void Render()
    {
        if (snapshot is null) return;
        var selectedId = Selected()?.Adapter.Id;
        var top = grid.FirstDisplayedScrollingRowIndex;

        grid.EmptyMessage = paused ? "Monitoring paused — click Resume to continue."
            : "No physical network adapters detected.";

        grid.SuspendLayout();
        var sameOrder = grid.RowCount == snapshot.Networks.Length &&
            Enumerable.Range(0, grid.RowCount).All(i => (grid.Rows[i].Tag as Readout)?.Adapter.Id == snapshot.Networks[i].Adapter.Id);
        if (!sameOrder)
        {
            grid.Rows.Clear();
            var rowH = ThemePalette.Scale(this, 48);
            for (var i = 0; i < snapshot.Networks.Length; i++)
            {
                var idx = grid.Rows.Add();
                grid.Rows[idx].Height = rowH;
            }
        }

        for (var index = 0; index < snapshot.Networks.Length; index++)
        {
            var item = snapshot.Networks[index];
            var adapter = item.Adapter;
            var quality = paused ? null : item.Quality;
            var excluded = Excluded(adapter.Id);
            var speedDisabled = !settings.SpeedEnabled || Options(adapter.Id).DisableSpeed;
            var route = adapter.Id == snapshot.Active ? "Active" :
                excluded ? "Excluded" :
                !adapter.Up ? "Offline" :
                IsPreferredForRoutableFamily(adapter, snapshot.Preferred) ? "Preferred" : "Standby";
            var health = excluded ? "Excluded" : paused ? "Paused" : !adapter.Up ? "Offline" :
                quality?.Status.ToString() ?? "Unknown";

            var trafficCell = item.Traffic is { } tr
                ? $"↓ {TrafficFormat.Rate(tr.RxBytesPerSec)} · ↑ {TrafficFormat.Rate(tr.TxBytesPerSec)}"
                : "—";
            var row = grid.Rows[index];
            row.Cells[0].Value = DisplayName(adapter);
            row.Cells[1].Value = adapter.Kind;
            row.Cells[2].Value = health;
            row.Cells[3].Value = quality?.State.Score?.ToString() ?? "—";
            row.Cells[4].Value = Metric(quality?.Latency, "ms");
            row.Cells[5].Value = Metric(quality?.Loss, "%");
            row.Cells[6].Value = Metric(quality?.Jitter, "ms");
            row.Cells[7].Value = speedDisabled ? "Off" : Metric(quality?.Mbps, "Mb/s");
            row.Cells[8].Value = trafficCell;
            row.Cells[9].Value = index + 1;
            row.Cells[10].Value = route;
            row.Tag = item;
            if (!sameOrder && selectedId == adapter.Id) row.Selected = true;
        }

        if (!sameOrder)
        {
            if (top >= 0 && top < grid.RowCount) grid.FirstDisplayedScrollingRowIndex = top;
            if (selectedId is not null && grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Tag is Readout match &&
                match.Adapter.Id == selectedId) grid.CurrentCell = grid.SelectedRows[0].Cells[0];
        }
        grid.ResumeLayout();
        grid.Invalidate();
        rendered = true;
        RebuildTraySwitchMenu();
        UpdateControlsState();
        UpdateSparkline();
        DrawSummary();
    }

    private void RebuildTraySwitchMenu()
    {
        var eligible = snapshot?.Networks.Where(n => n.Adapter.Eligible && !Excluded(n.Adapter.Id)).ToArray() ?? [];
        var sig = snapshot is null
            ? "null"
            : $"{armed}|{paused}|{busy}|{snapshot.Active}|" + string.Join(";", eligible.Select(item =>
                $"{item.Adapter.Id}:{DisplayName(item.Adapter)}:{item.Quality?.State.Score}:{item.Quality?.Latency:0}"));
        if (sig == lastTrayMenuSignature) return;
        lastTrayMenuSignature = sig;

        foreach (var old in traySwitchTo.DropDownItems.Cast<ToolStripItem>().ToArray())
            old.Dispose();
        traySwitchTo.DropDownItems.Clear();

        if (snapshot is null)
        {
            traySwitchTo.DropDownItems.Add(new ToolStripMenuItem("Waiting for scan…") { Enabled = false });
            ThemePalette.StyleItems(traySwitchTo.DropDownItems, palette);
            return;
        }
        if (eligible.Length == 0)
        {
            traySwitchTo.DropDownItems.Add(new ToolStripMenuItem("No eligible connections") { Enabled = false });
            ThemePalette.StyleItems(traySwitchTo.DropDownItems, palette);
            return;
        }
        foreach (var item in eligible)
        {
            var id = item.Adapter.Id;
            var scoreText = item.Quality?.State.Score is { } s ? $" • {s}" : "";
            var latText = item.Quality?.Latency is { } l ? $" • {l:0} ms" : "";
            var label = $"{DisplayName(item.Adapter)}{scoreText}{latText}";
            var menuItem = new ToolStripMenuItem(label, null, (_, _) => SwitchFromTray(id))
            {
                Checked = id == snapshot.Active,
                Enabled = armed && !paused && !busy
            };
            traySwitchTo.DropDownItems.Add(menuItem);
        }
        ThemePalette.StyleItems(traySwitchTo.DropDownItems, palette);
    }

    private async void SwitchFromTray(string adapterId)
    {
        try
        {
            if (busy || !armed || paused) return;
            manualSwitch = SwitchTo(adapterId, "Tray manual switch", notify: settings.NotifyOnSwitch);
            if (await manualSwitch)
            {
                settings.ManualAdapterId = adapterId;
                SetMode(Mode.Manual, save: false);
                Save();
                next = DateTimeOffset.UtcNow.AddSeconds(Math.Max(settings.IntervalSeconds, 8));
            }
        }
        catch (Exception error) { status = error.Message; }
    }

    private static bool IsPreferredForRoutableFamily(Adapter adapter, Dictionary<int, uint[]> preferred)
    {
        if (preferred.TryGetValue((int)AddressFamily.InterNetwork, out var v4) && v4.Contains(adapter.Index))
            return true;
        if (WindowsNetwork.HasGlobalIPv6(adapter) &&
            preferred.TryGetValue((int)AddressFamily.InterNetworkV6, out var v6) && v6.Contains(adapter.Index))
            return true;
        return false;
    }

    private void UpdateSparkline()
    {
        var target = Selected() ?? snapshot?.Networks.FirstOrDefault(item => item.Adapter.Id == snapshot.Active);
        if (target is null) sparkline.SetSamples("", []);
        else sparkline.SetSamples(DisplayName(target.Adapter), target.LatencyHistory);
    }

    private void DrawSummary()
    {
        var active = snapshot?.Networks.FirstOrDefault(item => item.Adapter.Id == snapshot.Active);
        var quality = paused ? null : active?.Quality;
        var name = active is null ? "—" : DisplayName(active.Adapter);
        var displayActiveName = name;
        if (snapshot?.Overlay == true)
            displayActiveName = snapshot.OverlayManaged
                ? (active is null ? "Proxy/TUN overlay" : $"{name} (Proxy/TUN)")
                : (active is null ? "Unmanaged route" : $"{name} / unmanaged");

        var healthText = paused ? "Paused" : quality?.Status.ToString() ?? "Unknown";
        var healthColor = HealthColor(quality?.Status, paused);
        activeCard.SetData(name, active is null ? ModeName(settings.Mode) : $"{active.Adapter.Kind}  •  {healthText}  •  {ModeName(settings.Mode)}", healthColor);

        var score = quality?.State.Score;
        scoreCard.SetData(score is { } s ? $"{s} / 100" : "—",
            score is { } ? $"Health: {healthText}" : paused ? "Monitoring paused" : "Collecting samples…",
            score is >= 85 ? palette.Success : score is >= 70 ? palette.Accent : score is >= 50 ? palette.Warning : palette.Danger,
            score);

        latencyCard.SetData(Metric(quality?.Latency, "ms"),
            $"Jitter: {Metric(quality?.Jitter, "ms")}  •  DNS: {ShortBool(quality?.Dns)}",
            quality?.Latency is { } lat && lat >= settings.PoorLatencyMs ? palette.Warning : palette.Accent);

        var activeSpeedOff = active is not null && (!settings.SpeedEnabled || Options(active.Adapter.Id).DisableSpeed);
        var sessionVol = active?.Traffic is { } tr ? $"  •  Used: {TrafficFormat.Volume(tr.SessionTotalBytes)}" : "";
        throughputCard.SetData(activeSpeedOff ? "Off" : Metric(quality?.Mbps, "Mb/s"),
            $"Loss: {Metric(quality?.Loss, "%")}  •  HTTPS: {ShortBool(quality?.Https)}{sessionVol}",
            quality?.Loss is { } loss && loss >= settings.PoorLossPercent ? palette.Danger : palette.Success);

        // Header status pills
        if (paused) statePill.SetState("Paused", palette.TextSecondary, palette.SurfaceAlt, pulse: false);
        else if (routing.RecoveryPending && !armed) statePill.SetState("Recovery Pending", palette.Warning, palette.WarningSoft, pulse: true);
        else if (armed) statePill.SetState("Switching Active", palette.Success, palette.SuccessSoft, pulse: true);
        else statePill.SetState("Monitoring Only", palette.Accent, palette.AccentSoft, pulse: false);

        if (snapshot?.Overlay == true)
        {
            overlayPill.Visible = true;
            if (snapshot.OverlayManaged) overlayPill.SetState("Proxy/TUN Managed", palette.Info, palette.InfoSoft);
            else overlayPill.SetState("Unmanaged Overlay", palette.Warning, palette.WarningSoft);
        }
        else overlayPill.Visible = false;

        // Data cap check across adapters
        (Readout Item, DataCapStatus Status)? capAlert = null;
        if (snapshot is not null)
        {
            foreach (var n in snapshot.Networks)
            {
                var cap = Options(n.Adapter.Id).DataCapMb;
                if (cap is not > 0 || n.Traffic is null) continue;
                var eval = DataCapEvaluator.Evaluate(n.Traffic.SessionTotalBytes, cap);
                if (eval.State is DataCapState.Warning or DataCapState.Exceeded)
                {
                    capAlert ??= (n, eval);
                    var notifyKey = $"{n.Adapter.Id}:{eval.State}";
                    if (soak is null && capNotified.Add(notifyKey))
                    {
                        var titleMsg = eval.State == DataCapState.Exceeded
                            ? $"{DisplayName(n.Adapter)} exceeded its {cap:0.#} MB session cap (speed tests paused)."
                            : $"{DisplayName(n.Adapter)} reached {eval.PercentUsed:0}% of its {cap:0.#} MB session cap.";
                        tray.ShowBalloonTip(4000, "NetSwitch Data Cap", titleMsg, ToolTipIcon.Warning);
                    }
                }
            }
        }

        // Contextual Alert Banner
        var managedTested = snapshot?.Networks.Where(n => n.Adapter.Eligible && !Excluded(n.Adapter.Id) && n.Quality is not null).ToArray() ?? [];
        if (routing.RecoveryPending && !armed)
            alertBanner.ShowAlert(AlertSeverity.Danger, "Saved Windows routing metrics are pending recovery from a previous session.", "Restore Now", Restore);
        else if (!paused && managedTested.Length > 0 && managedTested.All(n => n.Quality!.Status == Health.Offline))
            alertBanner.ShowAlert(AlertSeverity.Danger, "All eligible physical connections are currently offline.", "Diagnostics", () => ShowDiagnostics(Selected()?.Adapter.Id));
        else if (snapshot is { Overlay: true, OverlayManaged: false })
            alertBanner.ShowAlert(AlertSeverity.Warning, "An unmanaged VPN or overlay route has precedence. Switching is paused until resolved.", "Diagnostics", () => ShowDiagnostics(Selected()?.Adapter.Id));
        else if (capAlert is { } ca)
            alertBanner.ShowAlert(ca.Status.State == DataCapState.Exceeded ? AlertSeverity.Danger : AlertSeverity.Warning,
                $"{DisplayName(ca.Item.Adapter)}: {ca.Status.UsedMb:0.#} / {ca.Status.CapMb:0.#} MB used ({ca.Status.PercentUsed:0}%).",
                "Next Best", SwitchNextBest);
        else
            alertBanner.Clear();

        var last = lastSwitch?.ToLocalTime().ToString("HH:mm:ss") ?? "—";
        var check = paused ? "Paused" : cycle is { IsCompleted: false } ? "Probing…" :
            $"Next check: {Math.Max(0, (int)Math.Ceiling((next - DateTimeOffset.UtcNow).TotalSeconds))} s";
        var rightText = $"Last switch: {last}  •  {check}";
        if (countdownLabel.Text != rightText) countdownLabel.Text = rightText;

        var message = paused ? "Monitoring paused." : armed ? "Switching enabled." : "Monitoring only — click Enable Switching to manage routes.";
        var footer = $"{message}  {snapshot?.RouteStatus} {status}".Trim();
        if (notice.Text != footer) notice.Text = footer;

        var trayLine = $"Active Connection: {displayActiveName}";
        if (trayActive.Text != trayLine) trayActive.Text = trayLine;
        var key = paused || !rendered ? "Off" :
            quality?.Status is Health.Excellent or Health.Good ? "Healthy" :
            quality?.Status == Health.Offline || (snapshot?.Networks.Any(item => item.Quality?.Https == true) == false &&
                snapshot.Networks.Any(item => item.Quality?.Status == Health.Offline)) ? "Offline" : "Degraded";
        if (!ReferenceEquals(tray.Icon, indicators[key])) tray.Icon = indicators[key];

        var latPart = quality?.Latency is { } ms ? $" ({ms:0} ms)" : "";
        var rawTip = $"{(soak is null ? "NetSwitch" : "NetSwitch test")} • {key} • {name}{latPart}";
        var safeTip = rawTip.Length > 63 ? rawTip[..62] + "…" : rawTip;
        if (tray.Text != safeTip) tray.Text = safeTip;
        if (flyout is { IsDisposed: false, Visible: true })
            flyout.UpdateState(snapshot, settings.Mode, armed, paused, routing.RecoveryPending);
        if (miniWidget is { IsDisposed: false, Visible: true })
            miniWidget.UpdateDisplay(name, quality?.Status, paused, quality?.Latency, active?.Traffic);
        trayNextBest.Enabled = armed && !paused && !busy && snapshot is not null;
        trayWidget.Checked = showMiniWidget;
    }

    private Color HealthColor(Health? statusValue, bool isPaused) =>
        isPaused ? palette.TextSecondary : statusValue switch
        {
            Health.Excellent or Health.Good => palette.Success,
            Health.Fair or Health.Recovering => palette.Warning,
            Health.Poor or Health.Offline => palette.Danger,
            _ => palette.Accent
        };

    private void UpdateControlsState()
    {
        armButton.Enabled = !armed && !busy;
        armButton.Text = armed ? "✓ Switching Active" : "Enable Switching";
        armButton.Variant = armed ? ButtonVariant.Success : ButtonVariant.Primary;

        restoreButton.Enabled = !busy && (armed || routing.RecoveryPending);
        restoreButton.Variant = routing.RecoveryPending && !armed ? ButtonVariant.Danger : ButtonVariant.Default;

        toggle.Enabled = !busy;
        toggle.Text = paused ? "Resume" : "Pause";
        checkNowButton.Enabled = !busy && !paused;

        var selected = Selected();
        var hasSelection = selected is not null && !busy;
        moveUpButton.Enabled = hasSelection && grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Index > 0;
        moveDownButton.Enabled = hasSelection && grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Index < grid.RowCount - 1;
        manualButton.Enabled = hasSelection && armed && !paused && selected!.Adapter.Eligible && !Excluded(selected.Adapter.Id);
        testSpeedButton.Enabled = hasSelection && !paused && !speedTesting && selected!.Adapter.Eligible && (selected.Quality?.Https == true);
        testSpeedButton.Text = speedTesting ? "Testing…" : "Test Speed";
        renameButton.Enabled = hasSelection;
        excludeButton.Enabled = hasSelection && !armed;
        excludeButton.Text = selected is not null && Excluded(selected.Adapter.Id) ? "Include" : "Exclude";
        speedButton.Enabled = hasSelection;
        speedButton.Text = selected is not null && Options(selected.Adapter.Id).DisableSpeed ? "Enable Speed" : "Disable Speed";
        inspectButton.Enabled = hasSelection;
    }

    private void PaintGridCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= grid.RowCount || grid.Rows[e.RowIndex].Tag is not Readout item) return;
        var selected = (e.State & DataGridViewElementStates.Selected) != 0;
        var hovered = !selected && e.RowIndex == grid.HoveredRowIndex;

        void FillRowBg()
        {
            if (hovered)
            {
                using var b = new SolidBrush(palette.SurfaceHover);
                e.Graphics!.FillRectangle(b, e.CellBounds);
                using var border = new Pen(palette.Border);
                e.Graphics.DrawLine(border, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);
            }
            else e.PaintBackground(e.ClipBounds, selected);
        }

        if (e.ColumnIndex == 0)
        {
            FillRowBg();
            if (item.Adapter.Id == snapshot?.Active)
            {
                using var barPath = UiDraw.RoundedRect(new Rectangle(e.CellBounds.X + 2, e.CellBounds.Y + 8, 3, Math.Max(10, e.CellBounds.Height - 16)), 2);
                using var barBrush = new SolidBrush(palette.AccentLight);
                e.Graphics!.FillPath(barBrush, barPath);
            }
            var iconDim = ThemePalette.Scale(this, 20);
            var iconX = e.CellBounds.X + ThemePalette.Scale(this, 10);
            var iconRect = new Rectangle(iconX, e.CellBounds.Y + (e.CellBounds.Height - iconDim) / 2, iconDim, iconDim);
            var iconColor = item.Adapter.Id == snapshot?.Active ? palette.Accent :
                item.Adapter.Up ? palette.TextSecondary : palette.TextMuted;
            UiDraw.DrawAdapterGlyph(e.Graphics!, iconRect, item.Adapter.Kind, iconColor);

            var textX = iconRect.Right + ThemePalette.Scale(this, 10);
            var textW = Math.Max(20, e.CellBounds.Right - textX - 6);
            var topH = Math.Max(16, (int)(e.CellBounds.Height * 0.52));
            var botH = Math.Max(14, e.CellBounds.Height - topH - 4);
            var nameRect = new Rectangle(textX, e.CellBounds.Y + 3, textW, topH);
            var subRect = new Rectangle(textX, e.CellBounds.Y + topH, textW, botH);
            TextRenderer.DrawText(e.Graphics!, DisplayName(item.Adapter), gridBoldFont, nameRect, palette.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var ipv4 = item.Adapter.Addresses.FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork)?.ToString();
            var subtitle = ipv4 is null ? item.Adapter.Name : $"{item.Adapter.Name}  •  {ipv4}";
            TextRenderer.DrawText(e.Graphics!, subtitle, gridSubFont, subRect, palette.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.Handled = true;
            return;
        }

        if (e.ColumnIndex == 2)
        {
            FillRowBg();
            var label = e.FormattedValue?.ToString() ?? "Unknown";
            var (fill, fg) = label switch
            {
                "Excellent" or "Good" => (palette.SuccessSoft, palette.Success),
                "Fair" or "Recovering" => (palette.WarningSoft, palette.Warning),
                "Poor" or "Offline" => (palette.DangerSoft, palette.Danger),
                "Checking" => (palette.AccentSoft, palette.Accent),
                _ => (palette.SurfaceAlt, palette.TextSecondary)
            };
            UiDraw.DrawBadge(e.Graphics!, e.CellBounds, label, badgeFont, fill, fg);
            e.Handled = true;
            return;
        }

        if (e.ColumnIndex == 3)
        {
            FillRowBg();
            UiDraw.DrawScoreBar(e.Graphics!, e.CellBounds, paused ? null : item.Quality?.State.Score, gridBoldFont, palette);
            e.Handled = true;
            return;
        }

        if (e.ColumnIndex == 10)
        {
            FillRowBg();
            var label = e.FormattedValue?.ToString() ?? "Standby";
            var (fill, fg) = label switch
            {
                "Active" => (palette.Accent, Color.White),
                "Preferred" => (palette.AccentSoft, palette.Accent),
                "Offline" => (palette.DangerSoft, palette.Danger),
                _ => (palette.SurfaceAlt, palette.TextSecondary)
            };
            UiDraw.DrawBadge(e.Graphics!, e.CellBounds, label, badgeFont, fill, fg);
            e.Handled = true;
            return;
        }

        if (hovered)
        {
            FillRowBg();
            e.PaintContent(e.ClipBounds);
            e.Handled = true;
        }
    }

    private static string Metric(double? value, string unit) => value.HasValue ? $"{value:0.#} {unit}" : "—";
    private static string ShortBool(bool? value) => value == true ? "OK" : value == false ? "Fail" : "—";
    private static string ModeName(Mode mode) => mode == Mode.SmartAuto ? "Smart Auto" : mode.ToString();
    private string DisplayName(Adapter adapter) => Options(adapter.Id).Alias is { Length: > 0 } alias
        ? alias : adapter.NetworkName ?? adapter.Name;
    private bool Excluded(string id) => Options(id).Excluded;
    private AdapterSettings Options(string id) => settings.Adapters.GetValueOrDefault(id) ?? new();
    private Readout? Selected() => grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as Readout : null;

    private void SetMode(Mode mode, bool save = true)
    {
        var changed = settings.Mode != mode;
        if (changed && mode == Mode.Manual) settings.ManualAdapterId = snapshot?.Active;
        settings.Mode = mode;
        if (modeBar.SelectedIndex != (int)mode) modeBar.SelectedIndex = (int)mode;
        foreach (var item in trayModes) item.Value.Checked = item.Key == mode;
        if (save && changed) Save();
    }

    private void MovePriority(int offset)
    {
        var selected = Selected();
        if (selected is null || snapshot is null) return;
        var priorities = snapshot.Networks.Select(item => item.Adapter.Id).ToList();
        var at = priorities.IndexOf(selected.Adapter.Id);
        if (at < 0 || at + offset < 0 || at + offset >= priorities.Count) return;
        (priorities[at], priorities[at + offset]) = (priorities[at + offset], priorities[at]);
        priorities.AddRange(settings.Priority.Where(id => !priorities.Contains(id)).ToArray());
        settings.Priority = priorities;
        var lookup = snapshot.Networks.ToDictionary(item => item.Adapter.Id);
        snapshot = snapshot with { Networks = priorities.Where(lookup.ContainsKey).Select(id => lookup[id]).ToArray() };
        Save();
        Render();
    }

    private void SetDataCap()
    {
        if (Selected() is not { } item) return;
        var current = Options(item.Adapter.Id).DataCapMb;
        var answer = PromptText($"Session Data Cap (MB) for {DisplayName(item.Adapter)} — leave empty or 0 for unlimited",
            current is > 0 ? current.Value.ToString("0.#") : "");
        if (answer is null) return;
        var trimmed = answer.Trim();
        if (trimmed.Length == 0 || trimmed == "0")
        {
            ChangeAdapter(options => options with { DataCapMb = null });
            status = $"Removed data cap for {DisplayName(item.Adapter)}.";
            return;
        }
        if (!double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mb) ||
            !double.IsFinite(mb) || mb is < 1 or > 1_000_000)
        {
            status = "Enter a valid data cap in MB (e.g. 500 or 2048), or 0 to clear.";
            return;
        }
        ChangeAdapter(options => options with { DataCapMb = mb });
        status = $"Set session data cap for {DisplayName(item.Adapter)} to {mb:0.#} MB.";
    }

    private async void CheckSelectedPublicIp()
    {
        try
        {
            if (Selected() is not { } item) return;
            var name = DisplayName(item.Adapter);
            status = $"Checking public exit IP for {name}…";
            DrawSummary();
            var directTask = item.Adapter.Eligible
                ? Probes.CheckPublicIp(item.Adapter, settings.DeepCopy(), CancellationToken.None)
                : Task.FromResult<PublicIpInfo?>(null);
            var systemTask = Probes.CheckPublicIp(null, settings.DeepCopy(), CancellationToken.None);
            await Task.WhenAll(directTask, systemTask);
            var direct = await directTask;
            var sys = await systemTask;
            var dStr = direct is null ? "Unavailable" : $"{direct.Ip} ({direct.Country} / {direct.Colo})";
            var sStr = sys is null ? "Unavailable" : $"{sys.Ip} ({sys.Country} / {sys.Colo})";
            status = $"Direct ({name}): {dStr}  |  System/Proxy: {sStr}";
            DrawSummary();
        }
        catch (Exception error) { status = $"Public IP check failed: {error.Message}"; }
    }

    private async void SwitchNextBest()
    {
        try
        {
            if (busy || paused || snapshot is null) return;
            if (!armed) { status = "Enable switching before cycling to the next best connection."; DrawSummary(); return; }
            var states = snapshot.Networks.Where(item => !Excluded(item.Adapter.Id) && item.Adapter.Eligible)
                .Select(item => item.Quality?.State ?? new NetworkState(item.Adapter.Id, null, 0, 1, 0, 0, false)).ToArray();
            var targetId = policy.ChooseNextBest(states, snapshot.Active);
            if (targetId is null) { status = "No other healthy backup connection is available."; DrawSummary(); return; }
            manualSwitch = SwitchTo(targetId, "Next best switch", notify: settings.NotifyOnSwitch);
            if (await manualSwitch)
            {
                if (settings.Mode == Mode.Manual) { settings.ManualAdapterId = targetId; Save(); }
                next = DateTimeOffset.UtcNow.AddSeconds(Math.Max(settings.IntervalSeconds, 8));
            }
        }
        catch (Exception error) { status = error.Message; }
    }

    private void ToggleMiniWidget() => SetMiniWidgetVisible(!showMiniWidget);

    private void SetMiniWidgetVisible(bool visible)
    {
        showMiniWidget = visible;
        trayWidget.Checked = visible;
        if (visible)
        {
            if (miniWidget is null || miniWidget.IsDisposed)
            {
                miniWidget = new MiniWidget(Open, SwitchNextBest, () => SetMiniWidgetVisible(false));
                miniWidget.ApplyTheme(palette);
                miniWidget.PlaceAt(savedWidgetX, savedWidgetY);
            }
            miniWidget.Show();
            DrawSummary();
        }
        else if (miniWidget is { IsDisposed: false })
        {
            savedWidgetX = miniWidget.Left;
            savedWidgetY = miniWidget.Top;
            miniWidget.Hide();
        }
    }

    private void Rename()
    {
        if (Selected() is not { } item) return;
        var alias = PromptText("Rename Connection", DisplayName(item.Adapter));
        if (alias is not null) ChangeAdapter(options => options with { Alias = alias.Trim() });
    }

    private void ChangeAdapter(Func<AdapterSettings, AdapterSettings> change)
    {
        if (busy || Selected() is not { } item) return;
        var id = item.Adapter.Id;
        var previous = Options(id);
        var updated = change(previous);
        if (armed && previous.Excluded != updated.Excluded)
        {
            status = "Restore Defaults before changing managed adapter membership.";
            return;
        }
        settings.Adapters[id] = updated;
        Save();
        Render();
    }

    private async void Manual()
    {
        try
        {
            if (busy || Selected() is not { } item) return;
            if (!armed) { status = "Enable switching before selecting a manual connection."; return; }
            if (paused) { status = "Resume monitoring to verify the manual connection."; return; }
            var previousMode = settings.Mode;
            var previousManual = settings.ManualAdapterId;
            manualSwitch = SwitchTo(item.Adapter.Id, "Manual switch");
            var switched = await manualSwitch;
            if (switched)
            {
                settings.ManualAdapterId = item.Adapter.Id;
                SetMode(Mode.Manual, save: false);
                Save();
                next = DateTimeOffset.UtcNow.AddSeconds(Math.Max(settings.IntervalSeconds, 8));
            }
            else
            {
                settings.Mode = previousMode;
                settings.ManualAdapterId = previousManual;
            }
        }
        catch (Exception error) { status = error.Message; }
    }

    private async void RunSpeedNow()
    {
        try
        {
            if (busy || paused || speedTesting || Selected() is not { } item) return;
            if (item.Quality is not { Https: true } q) { status = "Wait for a healthy HTTPS check before testing speed."; return; }
            speedTesting = true;
            var name = DisplayName(item.Adapter);
            status = $"Running speed test on {name}…";
            UpdateControlsState();
            DrawSummary();
            var mbps = await Task.Run(() => monitor.RunSpeedCheckNow(item.Adapter, settings.DeepCopy(), q.IPv4, q.IPv6, CancellationToken.None));
            status = mbps.HasValue ? $"Speed test on {name}: {mbps.Value:0.#} Mb/s." : $"Speed test on {name} did not complete.";
            if (!exiting && !IsDisposed) CheckNow();
        }
        catch (Exception error) { status = $"Speed test failed: {error.Message}"; }
        finally
        {
            speedTesting = false;
            if (!IsDisposed) { UpdateControlsState(); DrawSummary(); }
        }
    }

    private async void CheckNow()
    {
        try
        {
            if (busy || paused || cycle is { IsCompleted: false }) return;
            next = DateTimeOffset.UtcNow;
            cycle = RunCycle();
            await cycle;
        }
        catch (Exception error) { status = error.Message; }
    }

    private void ShowDiagnostics(string? selectedAdapterId)
    {
        try
        {
            using var dialog = new DiagnosticsDialog(
                settings.DeepCopy(),
                snapshot,
                selectedAdapterId,
                events.ToArray(),
                DisplayName,
                async () =>
                {
                    var fresh = await Task.Run(() => monitor.Read(settings.DeepCopy(), paused: false, CancellationToken.None));
                    snapshot = fresh;
                    if (!exiting && !IsDisposed) Render();
                    return fresh;
                },
                () => windows.Read(),
                () => routing.RecoveryPending,
                IsDark(),
                soak is null ? ApplySuggestedSettings : null);
            dialog.ShowDialog(this);
        }
        catch (Exception error) { status = $"Diagnostics error: {error.Message}"; }
    }

    private async void ApplySuggestedSettings(Settings updated)
    {
        try
        {
            if (busy) return;
            JsonFile.Write(Preferences.Config, updated);
            settings = updated;
            await ResetMonitoring();
            status = "Applied recommended diagnostic tuning.";
        }
        catch (Exception error) { status = $"Could not save tuning: {error.Message}"; }
    }

    private void ShowHistory()
    {
        try
        {
            using var dialog = new HistoryDialog(events, soak is null ? ClearHistory : null, IsDark());
            dialog.ShowDialog(this);
        }
        catch (Exception error) { status = $"History error: {error.Message}"; }
    }

    private void ClearHistory()
    {
        events.Clear();
        lastSwitch = null;
        try { JsonFile.Write(Preferences.History, events); }
        catch (Exception error) { status = $"Could not clear history. {error.Message}"; }
    }

    private async void TogglePause()
    {
        try
        {
            if (busy) return;
            paused = !paused;
            trayToggle.Text = paused ? "Resume" : "Pause";
            UpdateControlsState();
            await ResetMonitoring();
        }
        catch (Exception error) { status = error.Message; }
    }

    private async Task ResetMonitoring()
    {
        busy = true;
        UpdateControlsState();
        try
        {
            activeCycle?.Cancel();
            if (cycle is not null)
            {
                try { await cycle; } catch { }
            }
            monitor.Dispose();
            monitor = new(windows);
            next = DateTimeOffset.UtcNow;
            if (paused) Render();
        }
        finally
        {
            busy = false;
            UpdateControlsState();
        }
    }

    private void EnableSwitching()
    {
        if (busy || soak is not null) return;
        if (!Program.Elevated) { Elevate("--arm"); return; }
        if (routing.RecoveryPending && !TryRestore()) return;
        armed = true;
        status = "";
        RebuildTraySwitchMenu();
        UpdateControlsState();
        DrawSummary();
    }

    private void Restore()
    {
        if (busy || soak is not null) return;
        if (routing.RecoveryPending && !Program.Elevated) { Elevate("--restore"); return; }
        TryRestore();
    }

    private bool TryRestore()
    {
        armed = false;
        try
        {
            routing.Restore();
            status = "Windows routing settings restored. Switching is disabled.";
            return true;
        }
        catch (Exception error)
        {
            status = $"Recovery still pending. {error.Message}";
            return false;
        }
        finally
        {
            RebuildTraySwitchMenu();
            UpdateControlsState();
            DrawSummary();
        }
    }

    private void Elevate(string argument)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Application.ExecutablePath, $"--handoff {argument}")
                { UseShellExecute = true, Verb = "runas" })?.Dispose();
            Exit();
        }
        catch (Win32Exception error) { status = $"Administrator access was not granted. {error.Message}"; }
    }

    private async void EditSettings()
    {
        if (busy || soak is not null) return;
        try
        {
            var startup = Preferences.Startup;
            using var dialog = new SettingsDialog(settings, startup, IsDark());
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Value is not { } updated) return;
            if (busy) { status = "A route operation is in progress. Try saving again shortly."; return; }
            JsonFile.Write(Preferences.Config, updated);
            settings = updated;
            SetMode(settings.Mode, save: false);
            Theme();
            await ResetMonitoring();
            status = "Settings saved.";
            if (dialog.StartWithWindows != startup) Preferences.Startup = dialog.StartWithWindows;
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private string? PromptText(string title, string original)
    {
        using var dialog = new Form
        {
            Text = title, MinimizeBox = false, MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, Font = Font, BackColor = palette.Canvas, ForeColor = palette.TextPrimary
        };
        ThemePalette.FitToScreen(dialog, 420, 128, 360, 120);
        dialog.HandleCreated += (_, _) => ThemePalette.ApplyTitleBar(dialog, palette.Dark);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(14), RowCount = 2, ColumnCount = 1 };
        panel.RowStyles.Add(new(SizeType.Percent, 100));
        panel.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(dialog, 42)));
        var input = new TextBox
        {
            Dock = DockStyle.Top, Text = original, MaxLength = 100,
            BackColor = palette.SurfaceAlt, ForeColor = palette.TextPrimary, BorderStyle = BorderStyle.FixedSingle
        };
        var commands = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 6, 0, 0) };
        var cancel = new RoundedButton { Text = "Cancel", DialogResult = DialogResult.Cancel };
        cancel.ApplyTheme(palette);
        cancel.Margin = new(8, 0, 0, 0);
        var ok = new RoundedButton { Text = "Save", DialogResult = DialogResult.OK, Variant = ButtonVariant.Primary };
        ok.ApplyTheme(palette);
        commands.Controls.AddRange([cancel, ok]);
        panel.Controls.Add(input);
        panel.Controls.Add(commands);
        dialog.Controls.Add(panel);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
    }

    private void Log(string name, string outcome)
    {
        events.Add(new(DateTimeOffset.UtcNow, name, outcome));
        if (events.Count > 200) events.RemoveAt(0);
        try { JsonFile.Write(Preferences.History, events); }
        catch (Exception error) { status += $" History could not be saved. {error.Message}"; }
    }

    private void Save()
    {
        if (soak is not null) return;
        try { JsonFile.Write(Preferences.Config, settings); }
        catch (Exception error) { status = $"Settings could not be saved. {error.Message}"; }
    }

    private void Theme()
    {
        currentDark = IsDark();
        palette = ThemePalette.For(currentDark);
        ThemePalette.ApplyTitleBar(this, currentDark);

        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        heading.ForeColor = palette.TextPrimary;
        versionTag.ForeColor = palette.TextSecondary;
        notice.ForeColor = palette.TextSecondary;
        countdownLabel.ForeColor = palette.TextSecondary;

        brandBadge.ApplyTheme(palette);
        modeBar.ApplyTheme(palette);
        alertBanner.ApplyTheme(palette);
        activeCard.ApplyTheme(palette);
        scoreCard.ApplyTheme(palette);
        latencyCard.ApplyTheme(palette);
        throughputCard.ApplyTheme(palette);
        sparkline.ApplyTheme(palette);
        gridCard.ApplyTheme(palette);
        footerCard.ApplyTheme(palette);

        grid.BackgroundColor = palette.Surface;
        grid.GridColor = palette.Border;
        grid.EmptyForeColor = palette.TextMuted;
        grid.DefaultCellStyle.BackColor = palette.Surface;
        grid.DefaultCellStyle.ForeColor = palette.TextPrimary;
        grid.DefaultCellStyle.SelectionBackColor = palette.SelectionBack;
        grid.DefaultCellStyle.SelectionForeColor = palette.TextPrimary;
        grid.ColumnHeadersDefaultCellStyle.BackColor = palette.GridHeaderBack;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = palette.TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = palette.GridHeaderBack;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = palette.TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.Font = gridHeaderFont;

        foreach (var button in Descendants(this).OfType<RoundedButton>())
            button.ApplyTheme(palette);

        if (tray.ContextMenuStrip is not null) ThemePalette.StyleMenu(tray.ContextMenuStrip, palette);
        ThemePalette.StyleMenu(gridMenu, palette);
        if (flyout is { IsDisposed: false }) flyout.ApplyTheme(palette);
        if (miniWidget is { IsDisposed: false }) miniWidget.ApplyTheme(palette);

        DrawSummary();
        Invalidate(true);
    }

    private bool IsDark() => settings.Theme == "Dark" || settings.Theme == "Follow System" && Preferences.DarkSystem;

    protected override void WndProc(ref Message message)
    {
        if (Program.WakeMessage != 0 && message.Msg == (int)Program.WakeMessage)
        {
            flyout?.HideImmediate();
            Open();
            return;
        }
        base.WndProc(ref message);
        const int WmSettingChange = 0x001A;
        if (message.Msg == WmSettingChange && settings?.Theme == "Follow System" && IsDark() != currentDark)
            Theme();
    }

    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

    private static Icon Indicator(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphic = Graphics.FromImage(bitmap);
        graphic.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(1, 1, 29, 29);
        var lighter = Color.FromArgb(255, Math.Min(255, color.R + 28), Math.Min(255, color.G + 28), Math.Min(255, color.B + 28));
        var darker = Color.FromArgb(255, Math.Max(0, color.R - 24), Math.Max(0, color.G - 24), Math.Max(0, color.B - 24));
        using var fill = new LinearGradientBrush(rect, lighter, darker, LinearGradientMode.ForwardDiagonal);
        using var ring = new Pen(Color.FromArgb(115, Color.White), 1.4f);
        using var pen = new Pen(Color.White, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        graphic.FillEllipse(fill, rect);
        graphic.DrawEllipse(ring, rect);
        graphic.DrawLines(pen, [new Point(8, 13), new Point(23, 13), new Point(19, 9)]);
        graphic.DrawLines(pen, [new Point(24, 19), new Point(9, 19), new Point(13, 23)]);
        var handle = bitmap.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint msg, uint action, IntPtr changeInfo);

    private void Open()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Bounds = ThemePalette.ClampToScreen(Bounds);
        Activate();
    }

    private async void Exit()
    {
        if (exiting) return;
        exiting = true;
        try
        {
            activeCycle?.Cancel();
            if (cycle is not null)
            {
                try { await cycle; } catch { }
            }
            if (manualSwitch is not null)
            {
                try { await manualSwitch; } catch { }
            }
            if (soak is null && Program.Elevated && routing.RecoveryPending && !TryRestore())
            {
                MessageBox.Show(this, status, "NetSwitch Recovery", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            if (!IsDisposed) Close();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        if (e.CloseReason == CloseReason.WindowsShutDown && !busy && Program.Elevated && routing.RecoveryPending)
            TryRestore();
        if (soak is null && WindowState != FormWindowState.Minimized)
        {
            try
            {
                var size = WindowState == FormWindowState.Normal ? ClientSize : RestoreBounds.Size;
                var wx = miniWidget is { IsDisposed: false } ? miniWidget.Left : savedWidgetX;
                var wy = miniWidget is { IsDisposed: false } ? miniWidget.Top : savedWidgetY;
                JsonFile.Write(Preferences.UiState, new UiStateData(size.Width, size.Height, WindowState == FormWindowState.Maximized, showMiniWidget, wx, wy));
            }
            catch { }
        }
        UiAnimator.CancelAll();
        clock.Dispose();
        monitor.Dispose();
        tips.Dispose();
        flyout?.Dispose();
        miniWidget?.Dispose();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Dispose();
        gridMenu.Dispose();
        foreach (var icon in indicators.Values) icon.Dispose();
        appIcon?.Dispose();
        titleFont.Dispose();
        versionFont.Dispose();
        gridHeaderFont.Dispose();
        gridBoldFont.Dispose();
        gridSubFont.Dispose();
        badgeFont.Dispose();
        base.OnFormClosing(e);
    }
}
