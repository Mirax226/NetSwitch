using System.Collections.Concurrent;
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
    private Dictionary<string, Icon> indicators = [];
    private string currentIndicatorKey = "Off";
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
    private readonly StatusPill schedulePill = new() { Visible = false };

    private readonly AlertBanner alertBanner = new();
    private readonly TableLayoutPanel kpiStrip = new() { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 10) };
    private readonly HeroSummaryCard heroCard = new();
    private readonly LatencySparkline sparkline = new();

    private readonly CardPanel gridCard = new() { Dock = DockStyle.Fill, Padding = new(10, 8, 10, 8), Margin = new(0, 0, 0, 6) };
    private readonly SmoothGrid grid = new() { Dock = DockStyle.Fill };
    private readonly ContextMenuStrip gridMenu = new();
    private readonly ContextMenuStrip toolsMenu = new();

    private readonly SegmentedBar modeBar = new("Smart Auto", "Priority", "Manual");
    private readonly RoundedButton checkNowButton = new() { Text = "↻", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton toggle = new() { Text = "Pause", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton armButton = new() { Text = "Enable Switching", Variant = ButtonVariant.Primary };
    private readonly RoundedButton restoreButton = new() { Text = "Restore", Variant = ButtonVariant.Default, Visible = false };
    private readonly RoundedButton settingsButton = new() { Text = "Settings", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton downloadsButton = new() { Text = "Downloads", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton insightsButton = new() { Text = "Insights", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton toolsButton = new() { Text = "Tools ▾", Variant = ButtonVariant.Ghost };

    private readonly RoundedButton moveUpButton = new() { Text = "↑", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton moveDownButton = new() { Text = "↓", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton manualButton = new() { Text = "Use Manually" };
    private readonly RoundedButton renameButton = new() { Text = "Rename", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton inspectButton = new() { Text = "Inspect", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton moreButton = new() { Text = "More ▾", Variant = ButtonVariant.Ghost };

    private readonly Label notice = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true };

    private TableLayoutPanel rootLayout = null!;
    private bool compactKpiMode;

    private readonly Font titleFont = new("Segoe UI Bold", 16.5f, FontStyle.Bold);
    private readonly Font versionFont = new("Segoe UI Semibold", 8.25f);
    private readonly Font gridHeaderFont = new("Segoe UI Semibold", 9f);
    private readonly Font gridBoldFont = new("Segoe UI Semibold", 9.25f);
    private readonly Font gridSubFont = new("Segoe UI", 8f);
    private readonly Font badgeFont = new("Segoe UI Semibold", 8.25f);
    private readonly Font noticeFont = new("Segoe UI", 8.5f);

    private ToolStripMenuItem trayOpenPanel = null!;
    private ToolStripMenuItem trayOpenMain = null!;
    private ToolStripMenuItem trayActive = null!;
    private ToolStripMenuItem traySwitchTo = null!;
    private ToolStripMenuItem trayNextBest = null!;
    private ToolStripMenuItem trayWidget = null!;
    private ToolStripMenuItem trayModeMenu = null!;
    private ToolStripMenuItem trayToolsMenu = null!;
    private ToolStripMenuItem trayToggle = null!;
    private ToolStripMenuItem trayDownloads = null!;
    private ToolStripMenuItem traySchedules = null!;
    private ToolStripMenuItem trayNames = null!;
    private ToolStripMenuItem trayUpdates = null!;
    private ToolStripMenuItem trayDiagnostics = null!;
    private ToolStripMenuItem trayRestore = null!;
    private ToolStripMenuItem trayExit = null!;
    private ToolStripMenuItem? toolsWidgetItem;
    private readonly Dictionary<Mode, ToolStripMenuItem> trayModes = [];
    private readonly List<SwitchEvent> events;
    private readonly UsageHistoryStore usageStore;
    private readonly AppUsageStore appUsageStore;
    private readonly UptimeTracker uptimeTracker;
    private readonly ProcessTrafficMonitor processTraffic = new();
    private readonly SpikeDetector spikeDetector = new();
    private readonly DownloadCatcher downloadCatcher = new();
    private readonly MultiWanDownloadManager downloadManager;
    private DownloadSuggestToast? downloadSuggestToast;
    private DownloadManagerDialog? downloadDialog;
    private readonly ConcurrentDictionary<string, GatewayCheckResult> gatewayResults = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CaptivePortalResult> portalResults = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> dnsFailStreak = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> lastAutoDnsAt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Rx, long Tx)> lastRecordedSession = new(StringComparer.Ordinal);
    private volatile ProxyHealthResult? proxyHealth;
    private SwitchToast? switchToast;
    private string? previousAdapterId;
    private string? lastAppliedLocationProfile;
    private bool wasAllOffline;
    private bool lastActiveWasOnline;
    private string? lastOnlineActiveId;
    private DateTimeOffset lastDisconnectSoundAt = DateTimeOffset.MinValue;
    private readonly Dictionary<string, DateOnly> scheduleTriggeredDates = new(StringComparer.Ordinal);
    private ScheduleRule? activeScheduleRule;
    private UpdateReleaseInfo? availableUpdate;
    private string? autoUpdatePromptedVersion;
    private bool startupUpdateChecked;
    private DateTimeOffset lastPersistAt = DateTimeOffset.UtcNow;
    private DateTimeOffset lastAuxCheckAt = DateTimeOffset.MinValue;
    private DateTimeOffset lastCycleCompletedAt = DateTimeOffset.UtcNow;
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
        Strings.CurrentLanguage = settings.Language;
        try { events = soak is null ? JsonFile.Read<List<SwitchEvent>>(Preferences.History) ?? [] : []; }
        catch (Exception error) { events = []; status = $"History could not be loaded. {error.Message}"; }
        usageStore = new(soak is null ? SafeRead<DailyUsageEntry[]>(Preferences.UsageHistory) : null);
        appUsageStore = new(soak is null ? SafeRead<AppUsageEntry[]>(Preferences.AppUsage) : null);
        uptimeTracker = new(soak is null ? SafeRead<UptimeAdapterRecord[]>(Preferences.UptimeHistory) : null);
        downloadManager = new(
            () => snapshot?.Networks.Select(n => n.Adapter).ToArray() ?? [],
            () => settings,
            persist: soak is null);

        appIcon = BrandIcons.LoadAppIcon();
        Icon = appIcon;
        RebuildTrayIcons();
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
        if (soak is null)
        {
            AppUpdater.CleanupLeftoverBackup(Application.ExecutablePath);
            SyncStartupRegistration(allowInstallElevated: Program.Elevated);
        }
        UpdateControlsState();
        DrawSummary();
        clock.Tick += (_, _) => Tick();
        clock.Start();
        if (soak is null)
            _ = CheckUpdatesLoopAsync();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, currentDark);
        if (Program.WakeMessage != 0)
            _ = ChangeWindowMessageFilterEx(Handle, Program.WakeMessage, 1 /* MSGFLT_ALLOW */, IntPtr.Zero);
        SyncGlobalHotkey();
        SyncDownloadCatcher();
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
            case Keys.F2: Rename(); return true;
            case Keys.Control | Keys.D: ShowDiagnostics(Selected()?.Adapter.Id); return true;
            case Keys.Control | Keys.I: ShowInsights(); return true;
            case Keys.Control | Keys.J: ShowDownloads(); return true;
            case Keys.Control | Keys.L: ShowSchedules(); return true;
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

        rootLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(18, 14, 18, 12), ColumnCount = 1, RowCount = 5 };
        rootLayout.RowStyles.Add(new(SizeType.AutoSize));       // 0: Clean 2-Line Minimalist Header
        rootLayout.RowStyles.Add(new(SizeType.AutoSize));       // 1: Contextual Alert Banner
        rootLayout.RowStyles.Add(new(SizeType.Absolute, 146));  // 2: 2-Card Hero Strip (HeroSummaryCard + Sparkline)
        rootLayout.RowStyles.Add(new(SizeType.Percent, 100));   // 3: Connections Grid Card
        rootLayout.RowStyles.Add(new(SizeType.Absolute, 44));   // 4: Minimal Bottom Strip (Actions + Quiet Status)
        Controls.Add(rootLayout);

        // Row 0: Clean 2-Line Minimalist Header (two independent rows so wide & 820px compact never overflow)
        var headerHost = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, Margin = new(0, 0, 0, 10) };
        headerHost.ColumnStyles.Add(new(SizeType.Percent, 100));
        headerHost.RowStyles.Add(new(SizeType.AutoSize));
        headerHost.RowStyles.Add(new(SizeType.AutoSize));

        var topRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new(0, 0, 0, 6) };
        topRow.ColumnStyles.Add(new(SizeType.Percent, 100));
        topRow.ColumnStyles.Add(new(SizeType.AutoSize));

        var brandFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new(0), Padding = new(0, 2, 0, 0) };
        brandBadge.Margin = new(0, 2, 10, 0);
        heading.Font = titleFont;
        heading.Margin = new(0, 1, 6, 0);
        versionTag.Font = versionFont;
        versionTag.Margin = new(0, 11, 10, 0);
        versionTag.Cursor = Cursors.Hand;
        versionTag.Click += (_, _) => ShowUpdater();
        statePill.Margin = new(0, 5, 6, 0);
        overlayPill.Margin = new(0, 5, 6, 0);
        schedulePill.Margin = new(0, 5, 6, 0);
        brandFlow.Controls.AddRange([brandBadge, heading, versionTag, statePill, overlayPill, schedulePill]);

        var topRightFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new(0, 2, 0, 0), Margin = new(0)
        };
        armButton.Click += (_, _) => EnableSwitching();
        restoreButton.Click += (_, _) => Restore();
        settingsButton.Click += (_, _) => EditSettings();
        foreach (var ctrl in new Control[] { armButton, restoreButton, settingsButton })
        {
            ctrl.Margin = new(6, 2, 0, 0);
            topRightFlow.Controls.Add(ctrl);
        }
        topRow.Controls.Add(brandFlow, 0, 0);
        topRow.Controls.Add(topRightFlow, 1, 0);

        var subRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new(0) };
        subRow.ColumnStyles.Add(new(SizeType.Percent, 100));
        subRow.ColumnStyles.Add(new(SizeType.AutoSize));

        modeBar.SelectedIndexChanged += (_, _) => { if (modeBar.SelectedIndex >= 0) SetMode((Mode)modeBar.SelectedIndex); };
        modeBar.Margin = new(0, 2, 0, 0);

        var subRightFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new(0, 2, 0, 0), Margin = new(0)
        };
        toolsButton.Click += (_, _) =>
        {
            if (toolsWidgetItem is not null) toolsWidgetItem.Checked = showMiniWidget;
            toolsMenu.Show(toolsButton, new Point(0, toolsButton.Height + 4));
        };
        insightsButton.Click += (_, _) => ShowInsights();
        downloadsButton.Click += (_, _) => ShowDownloads();
        toggle.Click += (_, _) => TogglePause();
        checkNowButton.Click += (_, _) => CheckNow();

        tips.SetToolTip(checkNowButton, "Run an immediate probe cycle now (F5)");
        tips.SetToolTip(toggle, "Pause or resume background connection monitoring");
        tips.SetToolTip(downloadsButton, "Multi-WAN Download Manager — combine all connections for faster downloads (Ctrl+J)");
        tips.SetToolTip(insightsButton, "App usage reports, 24h uptime, DNS benchmark, bufferbloat & quality optimizer (Ctrl+I)");
        tips.SetToolTip(toolsButton, "Schedules, Connection Names, Diagnostics, History, Widget & Updates");
        tips.SetToolTip(settingsButton, "Configure presets, thresholds, and appearance (Ctrl+,)");
        tips.SetToolTip(armButton, "Approve Administrator access to let NetSwitch manage Windows routing metrics");
        tips.SetToolTip(restoreButton, "Restore original Windows route & interface metrics and disable switching");

        foreach (var ctrl in new Control[] { toolsButton, insightsButton, downloadsButton, toggle, checkNowButton })
        {
            ctrl.Margin = new(5, 1, 0, 0);
            subRightFlow.Controls.Add(ctrl);
        }
        subRow.Controls.Add(modeBar, 0, 0);
        subRow.Controls.Add(subRightFlow, 1, 0);

        headerHost.Controls.Add(topRow, 0, 0);
        headerHost.Controls.Add(subRow, 0, 1);
        rootLayout.Controls.Add(headerHost, 0, 0);

        // Row 1: Contextual Alert Banner
        alertBanner.Height = ThemePalette.Scale(this, 40);
        alertBanner.Margin = new(0, 0, 0, 10);
        rootLayout.Controls.Add(alertBanner, 0, 1);

        // Row 2: 2-Card Hero Strip (HeroSummaryCard + Sparkline)
        rootLayout.Controls.Add(kpiStrip, 0, 2);
        ApplyResponsiveLayout(force: true);

        // Row 3: Connections Grid inside CardPanel
        foreach (var column in new (string Name, float Width, DataGridViewContentAlignment Align)[]
        {
            ("Network", 172, DataGridViewContentAlignment.MiddleLeft),
            ("Type", 66, DataGridViewContentAlignment.MiddleLeft),
            ("Health", 82, DataGridViewContentAlignment.MiddleCenter),
            ("Score", 62, DataGridViewContentAlignment.MiddleCenter),
            ("Latency", 66, DataGridViewContentAlignment.MiddleRight),
            ("Probe loss", 68, DataGridViewContentAlignment.MiddleRight),
            ("Jitter", 58, DataGridViewContentAlignment.MiddleRight),
            ("Speed", 68, DataGridViewContentAlignment.MiddleRight),
            ("Traffic", 94, DataGridViewContentAlignment.MiddleRight),
            ("Priority", 58, DataGridViewContentAlignment.MiddleCenter),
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

        RebuildGridMenu();
        RebuildToolsMenu();
        grid.ContextMenuStrip = gridMenu;

        gridCard.Controls.Add(grid);
        rootLayout.Controls.Add(gridCard, 0, 3);

        // Row 4: Minimalist Bottom Strip (5 compact actions left + quiet borderless status right)
        var bottomStrip = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0, 2, 0, 0) };
        bottomStrip.ColumnStyles.Add(new(SizeType.AutoSize));
        bottomStrip.ColumnStyles.Add(new(SizeType.Percent, 100));

        var leftActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Padding = new(0, 2, 0, 0), Margin = new(0)
        };
        moveUpButton.Click += (_, _) => MovePriority(-1);
        moveDownButton.Click += (_, _) => MovePriority(1);
        manualButton.Click += (_, _) => Manual();
        renameButton.Click += (_, _) => Rename();
        inspectButton.Click += (_, _) => ShowDiagnostics(Selected()?.Adapter.Id);
        moreButton.Click += (_, _) => gridMenu.Show(moreButton, new Point(0, moreButton.Height + 4));
        tips.SetToolTip(moveUpButton, "Move selected connection higher in Priority order (Alt+Up)");
        tips.SetToolTip(moveDownButton, "Move selected connection lower in Priority order (Alt+Down)");
        tips.SetToolTip(manualButton, "Switch immediately to this connection (requires Switching enabled)");
        tips.SetToolTip(renameButton, "Rename selected connection (F2)");
        tips.SetToolTip(inspectButton, "Inspect live probes and diagnostics for the selected connection");
        tips.SetToolTip(moreButton, "Speed test, public IP check, data cap, rename, exclude, and more");
        foreach (var btn in new[] { moveUpButton, moveDownButton, manualButton, renameButton, inspectButton, moreButton })
        {
            btn.Margin = new(0, 0, 6, 0);
            leftActions.Controls.Add(btn);
        }
        bottomStrip.Controls.Add(leftActions, 0, 0);

        notice.Font = noticeFont;
        notice.Margin = new(12, 0, 0, 0);
        bottomStrip.Controls.Add(notice, 1, 0);
        rootLayout.Controls.Add(bottomStrip, 0, 4);

        // Tray context menu — compact & grouped for Microsoft Surface HiDPI/touch
        // (preserving WindowsTests contract: "Switch to Next Best", "Floating Mini Widget", "Restore Original Settings", and last item "Exit")
        var menu = new ContextMenuStrip();
        trayOpenPanel = new ToolStripMenuItem("Open Quick Panel", null, (_, _) => EnsureFlyout().ShowNearTray());
        trayOpenMain = new ToolStripMenuItem("Open NetSwitch", null, (_, _) => { flyout?.HideImmediate(); Open(); });
        menu.Items.Add(trayOpenPanel);
        menu.Items.Add(trayOpenMain);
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
        trayModeMenu = new ToolStripMenuItem("Switching Mode");
        foreach (var mode in Enum.GetValues<Mode>())
        {
            var item = new ToolStripMenuItem(ModeName(mode), null, (_, _) => SetMode(mode));
            trayModes.Add(mode, item);
            trayModeMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(trayModeMenu);
        trayToggle = new ToolStripMenuItem("Pause", null, (_, _) => TogglePause());
        menu.Items.Add(trayToggle);
        trayToolsMenu = new ToolStripMenuItem("Tools & More");
        trayDownloads = new ToolStripMenuItem("Download Manager", null, (_, _) => { Open(); ShowDownloads(); });
        traySchedules = new ToolStripMenuItem("Schedules…", null, (_, _) => { Open(); ShowSchedules(); });
        trayNames = new ToolStripMenuItem("Connection Names…", null, (_, _) => { Open(); ShowConnectionNames(); });
        trayUpdates = new ToolStripMenuItem("Check for Updates…", null, (_, _) => { Open(); ShowUpdater(); });
        trayDiagnostics = new ToolStripMenuItem("Diagnostics", null, (_, _) => { Open(); ShowDiagnostics(Selected()?.Adapter.Id); });
        trayToolsMenu.DropDownItems.AddRange([trayDownloads, traySchedules, trayNames, trayUpdates, trayDiagnostics]);
        menu.Items.Add(trayToolsMenu);
        menu.Items.Add(new ToolStripSeparator());
        trayRestore = new ToolStripMenuItem("Restore Original Settings", null, (_, _) => Restore());
        trayExit = new ToolStripMenuItem("Exit", null, (_, _) => Exit());
        menu.Items.Add(trayRestore);
        menu.Items.Add(trayExit);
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
                Exit,
                () => { Open(); ShowInsights(); },
                ToggleQuietMode);
            flyout.ApplyTheme(palette);
            flyout.UpdateState(snapshot, settings.Mode, armed, paused, routing.RecoveryPending, settings.QuietMode);
        }
        return flyout;
    }

    private void ApplyMetricsForDpi()
    {
        var rowH = ThemePalette.Scale(this, 56);
        grid.RowTemplate.Height = rowH;
        foreach (DataGridViewRow row in grid.Rows) row.Height = rowH;
        grid.ColumnHeadersHeight = ThemePalette.Scale(this, 38);
        alertBanner.Height = ThemePalette.Scale(this, 42);
        rootLayout.RowStyles[4].Height = ThemePalette.Scale(this, 44);
    }

    private void ApplyResponsiveLayout(bool force = false)
    {
        var logicalWidth = ClientSize.Width * 96.0 / Math.Max(96, DeviceDpi);
        var nextCompactKpi = logicalWidth < 920;
        if (!force && nextCompactKpi == compactKpiMode) return;
        compactKpiMode = nextCompactKpi;

        kpiStrip.SuspendLayout();
        kpiStrip.Controls.Clear();
        kpiStrip.ColumnStyles.Clear();
        kpiStrip.RowStyles.Clear();

        if (compactKpiMode)
        {
            kpiStrip.ColumnCount = 1;
            kpiStrip.RowCount = 2;
            kpiStrip.ColumnStyles.Add(new(SizeType.Percent, 100));
            kpiStrip.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 148)));
            kpiStrip.RowStyles.Add(new(SizeType.Percent, 100));
            heroCard.Margin = new(0, 0, 0, 8);
            sparkline.Margin = new(0);
            kpiStrip.Controls.Add(heroCard, 0, 0);
            kpiStrip.Controls.Add(sparkline, 0, 1);
            rootLayout.RowStyles[2].Height = ThemePalette.Scale(this, 244);
        }
        else
        {
            kpiStrip.ColumnCount = 2;
            kpiStrip.RowCount = 1;
            kpiStrip.ColumnStyles.Add(new(SizeType.Percent, 64));
            kpiStrip.ColumnStyles.Add(new(SizeType.Percent, 36));
            kpiStrip.RowStyles.Add(new(SizeType.Percent, 100));
            heroCard.Margin = new(0, 0, 10, 0);
            sparkline.Margin = new(0);
            kpiStrip.Controls.Add(heroCard, 0, 0);
            kpiStrip.Controls.Add(sparkline, 1, 0);
            rootLayout.RowStyles[2].Height = ThemePalette.Scale(this, 146);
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
            RecordAnalyticsAndAuxChecks(result, options, readPaused, cancellation.Token);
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
                    if (soak is null && !settings.QuietMode)
                        tray.ShowBalloonTip(4500, "NetSwitch", Strings.T("Windows is unable to use the selected manual connection.", settings.Language), ToolTipIcon.Warning);
                }
                if (!unhealthy) manualAlert = false;
            }
            if (!armed || (result.Overlay && !result.OverlayManaged) || DateTimeOffset.UtcNow < nextRetry || cancellation.IsCancellationRequested) return;

            // Scheduled Internet Switching (time-based window & point triggers)
            if (settings.SchedulesEnabled && settings.Schedules.Count > 0)
            {
                var sched = ScheduleEvaluator.Evaluate(settings.Schedules, DateTimeOffset.Now, scheduleTriggeredDates);
                activeScheduleRule = sched.ActiveWindowRule;
                if (sched.ActiveWindowRule is { } winRule)
                {
                    var schedTarget = result.Networks.FirstOrDefault(n => n.Adapter.Id == winRule.AdapterId);
                    var targetHealthy = schedTarget is not null && schedTarget.Adapter.Eligible && !Excluded(schedTarget.Adapter.Id) &&
                        schedTarget.Quality is { Https: true } && schedTarget.Quality.Status != Health.Offline;
                    if (targetHealthy)
                    {
                        if (result.Active != winRule.AdapterId)
                            switchedThisCycle = await SwitchTo(winRule.AdapterId, Strings.FL("Schedule: {0}", settings.Language, winRule.Name), notify: settings.NotifyOnSwitch);
                        return; // Hold on scheduled connection while healthy during the window
                    }
                    if (!winRule.FallbackIfOffline) return;
                }
                else if (sched.TriggeredPointRule is { } ptRule)
                {
                    scheduleTriggeredDates[ptRule.Id] = DateOnly.FromDateTime(DateTime.Now);
                    var ptTarget = result.Networks.FirstOrDefault(n => n.Adapter.Id == ptRule.AdapterId);
                    var ptHealthy = ptTarget is not null && ptTarget.Adapter.Eligible && !Excluded(ptTarget.Adapter.Id) &&
                        ptTarget.Quality is { Https: true } && ptTarget.Quality.Status != Health.Offline;
                    if (ptHealthy && result.Active != ptRule.AdapterId)
                    {
                        switchedThisCycle = await SwitchTo(ptRule.AdapterId, Strings.FL("Schedule: {0}", settings.Language, ptRule.Name), notify: settings.NotifyOnSwitch);
                        if (switchedThisCycle && settings.Mode == Mode.Manual)
                        {
                            settings.ManualAdapterId = ptRule.AdapterId;
                            Save();
                        }
                        return;
                    }
                }
            }
            else
            {
                activeScheduleRule = null;
            }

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
        var prevId = snapshot.Active;
        var prevName = snapshot.Networks.FirstOrDefault(item => item.Adapter.Id == prevId) is { } prevItem ? DisplayName(prevItem.Adapter) : "None";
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
            previousAdapterId = prevId != id ? prevId : previousAdapterId;
            var outcome = string.IsNullOrWhiteSpace(reason) ? "Switched" : $"Switched — {reason}";
            status = $"Switched to {name} ({reason}).";
            Log(name, outcome);
            if (notify && soak is null && !settings.QuietMode)
                tray.ShowBalloonTip(3500, "NetSwitch", $"{Strings.F("Switched to {0}", name)} ({Strings.T(reason)})", ToolTipIcon.Info);
            if (soak is null && !settings.QuietMode && settings.SoundAlertsEnabled)
            {
                if (reason.Contains("Offline", StringComparison.OrdinalIgnoreCase) || reason.Contains("disconnected", StringComparison.OrdinalIgnoreCase))
                    TryPlayDisconnectSound();
                else
                    SoundCue.PlaySwitch(settings.SoundVolumePercent);
            }
            if (soak is null && settings.SwitchHooksEnabled && !string.IsNullOrWhiteSpace(settings.SwitchHookCommand))
                SwitchHookRunner.RunAsync(settings.SwitchHookCommand, name, prevName, reason, Options(id).DataCapMb is > 0);
            if (soak is null && !settings.QuietMode && settings.SwitchUndoToastEnabled &&
                !string.IsNullOrWhiteSpace(previousAdapterId) && !reason.Contains("Undo", StringComparison.OrdinalIgnoreCase))
            {
                var undoTarget = previousAdapterId;
                switchToast ??= new SwitchToast(() => _ = UndoLastSwitch(undoTarget));
                switchToast.ApplyTheme(palette);
                var avoid = downloadSuggestToast is { IsDisposed: false, Visible: true } ? downloadSuggestToast.Bounds : (Rectangle?)null;
                switchToast.ConfigureLayout(settings, avoid, OnPopupDragged);
                switchToast.ShowSwitch(name, reason, settings.SwitchUndoSeconds, () => _ = UndoLastSwitch(undoTarget));
            }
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

        grid.EmptyMessage = Strings.T(paused ? "Monitoring paused — click Resume to continue."
            : "No connected network adapters detected.", settings.Language);

        var visible = snapshot.Networks.Where(n => n.Adapter.Up || n.Adapter.Id == snapshot.Active).ToArray();
        grid.SuspendLayout();
        var sameOrder = grid.RowCount == visible.Length &&
            Enumerable.Range(0, grid.RowCount).All(i => (grid.Rows[i].Tag as Readout)?.Adapter.Id == visible[i].Adapter.Id);
        if (!sameOrder)
        {
            grid.Rows.Clear();
            var rowH = ThemePalette.Scale(this, 56);
            for (var i = 0; i < visible.Length; i++)
            {
                var idx = grid.Rows.Add();
                grid.Rows[idx].Height = rowH;
            }
        }

        for (var index = 0; index < visible.Length; index++)
        {
            var item = visible[index];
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
            var lang = settings.Language;
            var row = grid.Rows[index];
            row.Cells[0].Value = DisplayName(adapter);
            row.Cells[1].Value = Strings.T(ShortKind(adapter.Kind), lang);
            row.Cells[2].Value = health;
            row.Cells[3].Value = quality?.State.Score?.ToString() ?? "—";
            row.Cells[4].Value = Metric(quality?.Latency, "ms");
            row.Cells[5].Value = Metric(quality?.Loss, "%");
            row.Cells[6].Value = Metric(quality?.Jitter, "ms");
            row.Cells[7].Value = speedDisabled ? Strings.T("Off", lang) : Metric(quality?.Mbps, "Mb/s");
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
            traySwitchTo.DropDownItems.Add(new ToolStripMenuItem(Strings.T("Waiting for scan…", settings.Language)) { Enabled = false });
            ThemePalette.StyleItems(traySwitchTo.DropDownItems, palette);
            return;
        }
        if (eligible.Length == 0)
        {
            traySwitchTo.DropDownItems.Add(new ToolStripMenuItem(Strings.T("No eligible connections", settings.Language)) { Enabled = false });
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
        var lang = settings.Language;
        var active = snapshot?.Networks.FirstOrDefault(item => item.Adapter.Id == snapshot.Active);
        var quality = paused ? null : active?.Quality;
        var name = active is null ? "—" : DisplayName(active.Adapter);
        var displayActiveName = name;
        if (snapshot?.Overlay == true)
            displayActiveName = snapshot.OverlayManaged
                ? (active is null ? Strings.T("Proxy/TUN overlay", lang) : Strings.FL("{0} (Proxy/TUN)", lang, name))
                : (active is null ? Strings.T("Unmanaged route", lang) : Strings.FL("{0} / unmanaged", lang, name));

        var healthKey = paused ? "Paused" : quality?.Status.ToString() ?? "Unknown";
        var healthText = Strings.T(healthKey, lang);
        var healthColor = HealthColor(quality?.Status, paused);
        var activeSubtitle = active is null
            ? Strings.T(ModeName(settings.Mode), lang)
            : $"{Strings.T(ShortKind(active.Adapter.Kind), lang)}  •  {healthText}  •  {Strings.T(ModeName(settings.Mode), lang)}";
        var score = quality?.State.Score;
        var activeSpeedOff = active is not null && (!settings.SpeedEnabled || Options(active.Adapter.Id).DisableSpeed);
        var trafficVal = active?.Traffic is { } activeTr ? $"↓ {TrafficFormat.Rate(activeTr.RxBytesPerSec)}" : "—";
        var trafficSub = active?.Traffic is { } activeTr2
            ? $"↑ {TrafficFormat.Rate(activeTr2.TxBytesPerSec)}  •  {TrafficFormat.Volume(activeTr2.SessionTotalBytes)}"
            : Strings.T("Session 0 KB", lang);

        heroCard.SetData(
            name,
            activeSubtitle,
            active?.Adapter.Kind ?? "Ethernet",
            healthColor,
            score,
            [
                (Strings.T("LATENCY", lang), Metric(quality?.Latency, "ms"), Strings.FL("Jitter {0}  •  DNS {1}", lang, Metric(quality?.Jitter, "ms"), ShortBool(quality?.Dns)), palette.Accent),
                (Strings.T("PROBE LOSS", lang), Metric(quality?.Loss, "%"), Strings.FL("HTTPS {0}", lang, ShortBool(quality?.Https)), palette.Success),
                (Strings.T("SPEED", lang), activeSpeedOff ? Strings.T("Off", lang) : Metric(quality?.Mbps, "Mb/s"), Strings.T(activeSpeedOff ? "Disabled" : "Periodic check", lang), palette.Accent),
                (Strings.T("TRAFFIC", lang), trafficVal, trafficSub, palette.Info)
            ],
            healthLabel: healthText);

        // Header status pills
        if (paused) statePill.SetState(Strings.T("Paused", lang), palette.TextSecondary, palette.SurfaceAlt, pulse: false);
        else if (routing.RecoveryPending && !armed) statePill.SetState(Strings.T("Recovery Pending", lang), palette.Warning, palette.WarningSoft, pulse: true);
        else if (armed) statePill.SetState(Strings.T("Switching Active", lang), palette.Success, palette.SuccessSoft, pulse: true);
        else statePill.SetState(Strings.T("Monitoring Only", lang), palette.Accent, palette.AccentSoft, pulse: false);

        if (snapshot?.Overlay == true)
        {
            overlayPill.Visible = true;
            if (snapshot.OverlayManaged) overlayPill.SetState(Strings.T("Proxy/TUN Managed", lang), palette.Info, palette.InfoSoft);
            else overlayPill.SetState(Strings.T("Unmanaged Overlay", lang), palette.Warning, palette.WarningSoft);
        }
        else overlayPill.Visible = false;

        if (settings.SchedulesEnabled && activeScheduleRule is { } activeRule)
        {
            schedulePill.Visible = true;
            schedulePill.SetState(Strings.FL("Schedule: {0}", lang, activeRule.Name), palette.AccentLight, palette.AccentSoft, pulse: false);
        }
        else schedulePill.Visible = false;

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
                    if (soak is null && !settings.QuietMode && capNotified.Add(notifyKey))
                    {
                        var titleMsg = eval.State == DataCapState.Exceeded
                            ? $"{DisplayName(n.Adapter)} exceeded its {cap:0.#} MB session cap (speed tests paused)."
                            : $"{DisplayName(n.Adapter)} reached {eval.PercentUsed:0}% of its {cap:0.#} MB session cap.";
                        tray.ShowBalloonTip(4000, "NetSwitch Data Cap", titleMsg, ToolTipIcon.Warning);
                    }
                }
            }
        }

        var portalMatch = snapshot?.Networks.FirstOrDefault(n => portalResults.TryGetValue(n.Adapter.Id, out var cp) && cp.Detected);
        var proxyDownWhilePhysicalOk = settings.ProxyHealthCheckEnabled && snapshot?.Overlay == true &&
            proxyHealth is { Reachable: false } && active?.Quality?.Https == true;

        // Contextual Alert Banner & Disconnect Sound Detection
        var managedTested = snapshot?.Networks.Where(n => n.Adapter.Eligible && !Excluded(n.Adapter.Id) && n.Quality is not null).ToArray() ?? [];
        var allOfflineNow = !paused && managedTested.Length > 0 && managedTested.All(n => n.Quality!.Status == Health.Offline);
        var activeOnlineNow = !paused && active is not null && active.Adapter.Up && active.Quality is not null && active.Quality.Status != Health.Offline;
        var activeDropped = !paused && lastActiveWasOnline && lastOnlineActiveId is not null &&
            (active is null || !active.Adapter.Up || active.Quality?.Status == Health.Offline ||
             (active.Adapter.Id == lastOnlineActiveId && !activeOnlineNow));
        if ((allOfflineNow && !wasAllOffline) || activeDropped)
            TryPlayDisconnectSound();
        wasAllOffline = allOfflineNow;
        if (activeOnlineNow && active is not null)
        {
            lastActiveWasOnline = true;
            lastOnlineActiveId = active.Adapter.Id;
        }
        else if (activeDropped || allOfflineNow)
        {
            lastActiveWasOnline = false;
        }

        if (routing.RecoveryPending && !armed)
            alertBanner.ShowAlert(AlertSeverity.Danger, Strings.T("Saved Windows routing metrics are pending recovery from a previous session.", lang), Strings.T("Restore Now", lang), Restore);
        else if (allOfflineNow)
            alertBanner.ShowAlert(AlertSeverity.Danger, Strings.T("All eligible physical connections are currently offline.", lang), Strings.T("Diagnostics", lang), () => ShowDiagnostics(Selected()?.Adapter.Id));
        else if (portalMatch is not null && portalResults.TryGetValue(portalMatch.Adapter.Id, out var portalInfo))
            alertBanner.ShowAlert(AlertSeverity.Warning, Strings.FL("Captive portal sign-in required on {0}.", lang, DisplayName(portalMatch.Adapter)), Strings.T("Open Login", lang), () =>
            {
                try { Process.Start(new ProcessStartInfo(portalInfo.LoginUrl ?? "http://www.msftconnecttest.com/redirect") { UseShellExecute = true })?.Dispose(); } catch { }
            });
        else if (proxyDownWhilePhysicalOk)
            alertBanner.ShowAlert(AlertSeverity.Warning, Strings.FL("Physical internet ({0}) is healthy, but System / Proxy egress is unreachable ({1}).", lang, name, proxyHealth!.Detail), Strings.T("Insights", lang), ShowInsights);
        else if (snapshot is { Overlay: true, OverlayManaged: false })
            alertBanner.ShowAlert(AlertSeverity.Warning, Strings.T("An unmanaged VPN or overlay route has precedence. Switching is paused until resolved.", lang), Strings.T("Diagnostics", lang), () => ShowDiagnostics(Selected()?.Adapter.Id));
        else if (capAlert is { } ca)
            alertBanner.ShowAlert(ca.Status.State == DataCapState.Exceeded ? AlertSeverity.Danger : AlertSeverity.Warning,
                Strings.FL("{0}: {1} / {2} MB used ({3}%).", lang, DisplayName(ca.Item.Adapter), $"{ca.Status.UsedMb:0.#}", $"{ca.Status.CapMb:0.#}", $"{ca.Status.PercentUsed:0}"),
                Strings.T("Next Best", lang), SwitchNextBest);
        else if (availableUpdate is { } upd && !settings.QuietMode)
            alertBanner.ShowAlert(AlertSeverity.Info, Strings.FL("Update v{0} is available.", lang, upd.Version), Strings.T("Update Now", lang), ShowUpdater);
        else
            alertBanner.Clear();

        var last = lastSwitch?.ToLocalTime().ToString("HH:mm:ss") ?? "—";
        var check = paused ? Strings.T("Paused", lang) : cycle is { IsCompleted: false } ? Strings.T("Probing…", lang) :
            Strings.FL("Next check {0} s", lang, Math.Max(0, (int)Math.Ceiling((next - DateTimeOffset.UtcNow).TotalSeconds)));
        var lead = !string.IsNullOrWhiteSpace(status) ? status
            : !string.IsNullOrWhiteSpace(snapshot?.RouteStatus) ? snapshot.RouteStatus
            : paused ? Strings.T("Monitoring paused", lang)
            : armed ? Strings.T("Switching active", lang) : Strings.T("Monitoring only", lang);
        var footerLine = Strings.FL("{0}  •  Last switch {1}  •  {2}", lang, lead, last, check);
        if (notice.Text != footerLine) notice.Text = footerLine;

        var trayLine = Strings.FL("Active Connection: {0}", lang, displayActiveName);
        if (trayActive.Text != trayLine) trayActive.Text = trayLine;
        var key = paused || !rendered ? "Off" :
            quality?.Status is Health.Excellent or Health.Good ? "Healthy" :
            quality?.Status == Health.Offline || (snapshot?.Networks.Any(item => item.Quality?.Https == true) == false &&
                snapshot.Networks.Any(item => item.Quality?.Status == Health.Offline)) ? "Offline" : "Degraded";
        currentIndicatorKey = key;
        if (!ReferenceEquals(tray.Icon, indicators[key])) tray.Icon = indicators[key];

        var latPart = quality?.Latency is { } ms ? $" ({ms:0} ms)" : "";
        var rawTip = $"{(soak is null ? "NetSwitch" : "NetSwitch test")} • {key} • {name}{latPart}";
        var safeTip = rawTip.Length > 63 ? rawTip[..62] + "…" : rawTip;
        if (tray.Text != safeTip) tray.Text = safeTip;
        if (flyout is { IsDisposed: false, Visible: true })
            flyout.UpdateState(snapshot, settings.Mode, armed, paused, routing.RecoveryPending, settings.QuietMode);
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
        armButton.Visible = !armed;
        armButton.Enabled = !armed && !busy;

        restoreButton.Visible = armed || routing.RecoveryPending;
        restoreButton.Enabled = !busy && (armed || routing.RecoveryPending);
        restoreButton.Variant = routing.RecoveryPending && !armed ? ButtonVariant.Danger : ButtonVariant.Default;

        toggle.Enabled = !busy;
        toggle.Text = Strings.T(paused ? "Resume" : "Pause", settings.Language);
        checkNowButton.Enabled = !busy && !paused;

        var selected = Selected();
        var hasSelection = selected is not null && !busy;
        moveUpButton.Enabled = hasSelection && grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Index > 0;
        moveDownButton.Enabled = hasSelection && grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Index < grid.RowCount - 1;
        manualButton.Enabled = hasSelection && armed && !paused && selected!.Adapter.Eligible && !Excluded(selected.Adapter.Id);
        renameButton.Enabled = hasSelection;
        inspectButton.Enabled = hasSelection;
        moreButton.Enabled = hasSelection;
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
            var iconDim = ThemePalette.Scale(this, 30);
            var iconX = e.CellBounds.X + ThemePalette.Scale(this, 10);
            var iconRect = new Rectangle(iconX, e.CellBounds.Y + (e.CellBounds.Height - iconDim) / 2, iconDim, iconDim);
            var iconTint = UiDraw.AdapterTint(item.Adapter.Kind, palette, item.Adapter.Up);
            UiDraw.DrawAdapterTile(e.Graphics!, iconRect, item.Adapter.Kind, iconTint, palette, hero: item.Adapter.Id == snapshot?.Active);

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
            var healthKey = e.FormattedValue?.ToString() ?? "Unknown";
            var (fill, fg) = healthKey switch
            {
                "Excellent" or "Good" => (palette.SuccessSoft, palette.Success),
                "Fair" or "Recovering" => (palette.WarningSoft, palette.Warning),
                "Poor" or "Offline" => (palette.DangerSoft, palette.Danger),
                "Checking" => (palette.AccentSoft, palette.Accent),
                _ => (palette.SurfaceAlt, palette.TextSecondary)
            };
            UiDraw.DrawBadge(e.Graphics!, e.CellBounds, Strings.T(healthKey, settings.Language), badgeFont, fill, fg);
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

        if (e.ColumnIndex == 8)
        {
            FillRowBg();
            if (item.Traffic is { } tr)
            {
                var pad = ThemePalette.Scale(this, 6);
                var topH = Math.Max(16, (int)(e.CellBounds.Height * 0.50));
                var botH = Math.Max(14, e.CellBounds.Height - topH - 4);
                var rxRect = new Rectangle(e.CellBounds.X + pad, e.CellBounds.Y + 4, Math.Max(20, e.CellBounds.Width - pad * 2), topH);
                var txRect = new Rectangle(e.CellBounds.X + pad, e.CellBounds.Y + topH, Math.Max(20, e.CellBounds.Width - pad * 2), botH);
                TextRenderer.DrawText(e.Graphics!, $"↓ {TrafficFormat.Rate(tr.RxBytesPerSec)}", gridBoldFont, rxRect, palette.TextPrimary,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(e.Graphics!, $"↑ {TrafficFormat.Rate(tr.TxBytesPerSec)}", gridSubFont, txRect, palette.TextSecondary,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(e.Graphics!, "—", gridSubFont, e.CellBounds, palette.TextMuted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            e.Handled = true;
            return;
        }

        if (e.ColumnIndex == 10)
        {
            FillRowBg();
            var routeKey = e.FormattedValue?.ToString() ?? "Standby";
            var (fill, fg) = routeKey switch
            {
                "Active" => (palette.Accent, Color.White),
                "Preferred" => (palette.AccentSoft, palette.Accent),
                "Offline" => (palette.DangerSoft, palette.Danger),
                _ => (palette.SurfaceAlt, palette.TextSecondary)
            };
            UiDraw.DrawBadge(e.Graphics!, e.CellBounds, Strings.T(routeKey, settings.Language), badgeFont, fill, fg);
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

    private static string ShortKind(string kind) => kind switch
    {
        "USB tethering" => "USB",
        "Mobile broadband" => "Mobile",
        _ => kind
    };
    private static string Metric(double? value, string unit) => value.HasValue ? $"{value:0.#} {unit}" : "—";
    private static string ShortBool(bool? value) => value == true ? Strings.T("OK") : value == false ? Strings.T("Fail") : "—";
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
        var answer = PromptText(Strings.FL("Session Data Cap (MB) for {0} — leave empty or 0 for unlimited", settings.Language, DisplayName(item.Adapter)),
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
                miniWidget.ConfigureBehavior(settings.MiniWidgetEdgeSnap, settings.MiniWidgetHideFullscreen);
                miniWidget.PlaceAt(savedWidgetX, savedWidgetY);
            }
            miniWidget.SetUserVisible(true);
            DrawSummary();
        }
        else if (miniWidget is { IsDisposed: false })
        {
            savedWidgetX = miniWidget.Left;
            savedWidgetY = miniWidget.Top;
            miniWidget.SetUserVisible(false);
        }
    }

    private void Rename()
    {
        if (Selected() is not { } item) return;
        var orig = item.Adapter.NetworkName ?? item.Adapter.Name;
        var title = $"{Strings.T("Rename Connection", settings.Language)} — {orig}";
        var alias = PromptText(title, DisplayName(item.Adapter));
        if (alias is not null) ChangeAdapter(options => options with { Alias = alias.Trim() });
    }

    private IReadOnlyList<KnownConnectionItem> BuildKnownConnections()
    {
        var list = new List<KnownConnectionItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (snapshot is not null)
        {
            foreach (var n in snapshot.Networks)
            {
                if (seen.Add(n.Adapter.Id))
                    list.Add(new KnownConnectionItem(n.Adapter.Id, DisplayName(n.Adapter), n.Adapter.NetworkName ?? n.Adapter.Name, n.Adapter.Kind));
            }
        }
        foreach (var (id, opt) in settings.Adapters)
        {
            if (seen.Add(id))
            {
                var label = string.IsNullOrWhiteSpace(opt.Alias) ? id : opt.Alias;
                list.Add(new KnownConnectionItem(id, label, id, "Ethernet"));
            }
        }
        return list;
    }

    private void ShowConnectionNames()
    {
        try
        {
            var conns = BuildKnownConnections();
            var aliases = settings.Adapters.ToDictionary(p => p.Key, p => p.Value.Alias, StringComparer.Ordinal);
            using var dlg = new ConnectionNamesDialog(conns, aliases, IsDark());
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            foreach (var (id, alias) in dlg.ResultAliases)
            {
                var existing = Options(id);
                settings.Adapters[id] = existing with { Alias = alias };
            }
            Save();
            lastTrayMenuSignature = "";
            if (snapshot is not null) Render();
            DrawSummary();
        }
        catch (Exception error) { status = error.Message; }
    }

    private void ShowSchedules()
    {
        try
        {
            using var dlg = new ScheduleDialog(settings.SchedulesEnabled, settings.Schedules, BuildKnownConnections(), IsDark());
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            settings.SchedulesEnabled = dlg.ResultEnabled;
            settings.Schedules = dlg.ResultRules;
            Save();
            activeScheduleRule = settings.SchedulesEnabled
                ? ScheduleEvaluator.Evaluate(settings.Schedules, DateTimeOffset.Now, scheduleTriggeredDates).ActiveWindowRule
                : null;
            DrawSummary();
        }
        catch (Exception error) { status = error.Message; }
    }

    private void ShowUpdater()
    {
        try
        {
            using var dlg = new UpdateDialog(
                settings.UpdateSourceUrl,
                settings.AutoCheckUpdatesEnabled,
                settings.AutoInstallUpdatesEnabled,
                availableUpdate,
                IsDark(),
                (url, autoCheck, autoInstall) =>
                {
                    if (settings.UpdateSourceUrl != url
                        || settings.AutoCheckUpdatesEnabled != autoCheck
                        || settings.AutoInstallUpdatesEnabled != autoInstall)
                    {
                        settings.UpdateSourceUrl = url;
                        settings.AutoCheckUpdatesEnabled = autoCheck;
                        settings.AutoInstallUpdatesEnabled = autoInstall;
                        Save();
                    }
                },
                stagedExe => AppUpdater.LaunchSelfUpdateAndExit(stagedExe, armed, !Visible, Exit));
            dlg.ShowDialog(this);
        }
        catch (Exception error) { status = error.Message; }
    }

    private async Task CheckUpdatesLoopAsync()
    {
        if (startupUpdateChecked) return;
        startupUpdateChecked = true;
        try
        {
            await Task.Delay(8000).ConfigureAwait(false);
            while (!exiting && !IsDisposed)
            {
                if (settings.AutoCheckUpdatesEnabled)
                {
                    try
                    {
                        var source = UpdateSourceParser.ResolveEffectiveSource(settings.UpdateSourceUrl);
                        var res = await AppUpdater.CheckForUpdateAsync(source, CancellationToken.None).ConfigureAwait(false);
                        if (res.UpdateAvailable && res.Release is { } rel && IsHandleCreated && !IsDisposed)
                        {
                            BeginInvoke(() =>
                            {
                                availableUpdate = rel;
                                DrawSummary();
                            });

                            var activeDownloads = downloadManager.TotalAggregateSpeedBytesPerSec() > 0
                                || downloadManager.Snapshot().Any(d => d.Status is DownloadStatus.Downloading or DownloadStatus.Probing);
                            if (settings.AutoInstallUpdatesEnabled
                                && !settings.QuietMode
                                && !activeDownloads
                                && !string.Equals(autoUpdatePromptedVersion, rel.Version, StringComparison.Ordinal))
                            {
                                autoUpdatePromptedVersion = rel.Version;
                                var staged = await AppUpdater.StageFromReleaseAsync(rel, null, CancellationToken.None).ConfigureAwait(false);
                                if (!exiting && IsHandleCreated && !IsDisposed)
                                {
                                    BeginInvoke(() =>
                                    {
                                        if (exiting || IsDisposed) return;
                                        switchToast ??= new SwitchToast(() => { });
                                        switchToast.ApplyTheme(palette);
                                        switchToast.ShowUpdateCountdown(
                                            rel.Version,
                                            10,
                                            settings,
                                            () => AppUpdater.LaunchSelfUpdateAndExit(staged.StagedExePath, armed, !Visible, Exit),
                                            () =>
                                            {
                                                status = Strings.F("Update v{0} ready — click Update Now in the banner when ready.", rel.Version);
                                                DrawSummary();
                                            });
                                    });
                                }
                            }
                        }
                    }
                    catch { }
                }

                await Task.Delay(TimeSpan.FromHours(6)).ConfigureAwait(false);
            }
        }
        catch { }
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
            trayToggle.Text = Strings.T(paused ? "Resume" : "Pause", settings.Language);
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
        if (routing.RecoveryPending && !TryRestore(interactive: true)) return;
        armed = true;
        status = "";
        SyncStartupRegistration(allowInstallElevated: true);
        RebuildTraySwitchMenu();
        UpdateControlsState();
        DrawSummary();
    }

    private void Restore()
    {
        if (busy || soak is not null) return;
        if (routing.RecoveryPending && !Program.Elevated) { Elevate("--restore"); return; }
        TryRestore(interactive: true);
    }

    private bool TryRestore(bool interactive = false)
    {
        armed = false;
        var lang = settings.Language;
        try
        {
            routing.Restore();
            status = Strings.T("Windows routing settings restored. Switching is disabled.", lang);
            return true;
        }
        catch (InvalidOperationException error) when (interactive)
        {
            var answer = MessageBox.Show(
                this,
                Strings.T("Some saved Windows routes or interface metrics were modified externally.\nNetSwitch has already restored all unchanged entries.\n\nKeep the external network settings and clear the pending recovery state?", lang),
                Strings.T("Recovery Pending", lang),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (answer == DialogResult.Yes)
            {
                try
                {
                    var summary = routing.RestoreBestEffort();
                    status = Strings.FL("Recovery cleared (restored {0} metrics; kept {1} external changes).", lang,
                        summary.RestoredRoutes + summary.RestoredInterfaces, summary.SkippedExternal);
                    return true;
                }
                catch (Exception bestEffortErr)
                {
                    status = $"Recovery still pending. {bestEffortErr.Message}";
                    return false;
                }
            }
            status = $"Recovery still pending. {error.Message}";
            return false;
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
            var startup = Preferences.Startup || (settings.ElevatedStartupTask && StartupTaskManager.IsInstalled());
            using var dialog = new SettingsDialog(settings, startup, IsDark())
            {
                OnOpenConnectionNames = ShowConnectionNames,
                OnOpenSchedules = ShowSchedules,
                OnOpenUpdater = ShowUpdater
            };
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Value is not { } updated) return;
            if (busy) { status = "A route operation is in progress. Try saving again shortly."; return; }
            var prevElevated = settings.ElevatedStartupTask;
            var prevTrayStyle = settings.TrayIconStyle;
            if (!dialog.StartWithWindows) updated = updated with { ElevatedStartupTask = false };
            JsonFile.Write(Preferences.Config, updated);
            settings = updated;
            Strings.CurrentLanguage = settings.Language;
            SetMode(settings.Mode, save: false);
            if (updated.TrayIconStyle != prevTrayStyle) RebuildTrayIcons();
            ApplyLocalization();
            SyncGlobalHotkey();
            SyncDownloadCatcher();
            downloadsButton.Visible = settings.MultiWanDownloaderEnabled;
            miniWidget?.ConfigureBehavior(settings.MiniWidgetEdgeSnap, settings.MiniWidgetHideFullscreen);
            Theme();
            await ResetMonitoring();
            status = Strings.T("Settings saved.", settings.Language);

            if (!dialog.StartWithWindows)
            {
                Preferences.Startup = false;
                if (prevElevated || StartupTaskManager.IsInstalled())
                    StartupTaskManager.RemoveElevatedTask();
            }
            else if (updated.ElevatedStartupTask)
            {
                if (Program.Elevated)
                {
                    var (ok, taskMsg) = StartupTaskManager.InstallElevatedTask(Application.ExecutablePath);
                    if (ok) Preferences.Startup = false;
                    status = taskMsg;
                }
                else
                {
                    Preferences.Startup = true;
                    status = Strings.T("Standard startup enabled; click Enable Switching once to upgrade to no-UAC Administrator startup.", settings.Language);
                }
            }
            else
            {
                if (prevElevated || StartupTaskManager.IsInstalled())
                    StartupTaskManager.RemoveElevatedTask();
                Preferences.Startup = true;
            }
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void SyncStartupRegistration(bool allowInstallElevated)
    {
        try
        {
            if (settings.ElevatedStartupTask)
            {
                if (Program.Elevated && allowInstallElevated)
                {
                    var (ok, _) = StartupTaskManager.InstallElevatedTask(Application.ExecutablePath);
                    if (ok) Preferences.Startup = false;
                }
                else if (!Program.Elevated && !StartupTaskManager.IsInstalled())
                {
                    Preferences.Startup = true;
                }
            }
            else
            {
                Preferences.RefreshStartupPathIfEnabled();
            }
        }
        catch { }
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
        var cancel = new RoundedButton { Text = Strings.T("Cancel", settings.Language), DialogResult = DialogResult.Cancel };
        cancel.ApplyTheme(palette);
        cancel.Margin = new(8, 0, 0, 0);
        var ok = new RoundedButton { Text = Strings.T("Save", settings.Language), DialogResult = DialogResult.OK, Variant = ButtonVariant.Primary };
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

        brandBadge.ApplyTheme(palette);
        modeBar.ApplyTheme(palette);
        alertBanner.ApplyTheme(palette);
        heroCard.ApplyTheme(palette);
        sparkline.ApplyTheme(palette);
        gridCard.ApplyTheme(palette);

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
        ThemePalette.StyleMenu(toolsMenu, palette);
        if (flyout is { IsDisposed: false }) flyout.ApplyTheme(palette);
        if (miniWidget is { IsDisposed: false }) miniWidget.ApplyTheme(palette);
        if (switchToast is { IsDisposed: false }) switchToast.ApplyTheme(palette);
        if (downloadSuggestToast is { IsDisposed: false }) downloadSuggestToast.ApplyTheme(palette);
        if (downloadDialog is { IsDisposed: false }) downloadDialog.ApplyThemeAndLanguage(palette, settings.DeepCopy());
        downloadsButton.Visible = settings.MultiWanDownloaderEnabled;
        ApplyLocalization();

        DrawSummary();
        Invalidate(true);
    }

    private void RebuildTrayIcons()
    {
        var colorBg = string.Equals(settings.TrayIconStyle, "StatusColor", StringComparison.Ordinal);
        var nextIcons = new Dictionary<string, Icon>
        {
            ["Off"] = BrandIcons.CreateTrayIcon(Color.FromArgb(119, 130, 148), colorBg),
            ["Healthy"] = BrandIcons.CreateTrayIcon(Color.FromArgb(16, 185, 129), colorBg),
            ["Degraded"] = BrandIcons.CreateTrayIcon(Color.FromArgb(245, 158, 11), colorBg),
            ["Offline"] = BrandIcons.CreateTrayIcon(Color.FromArgb(244, 63, 94), colorBg)
        };
        var previous = indicators;
        indicators = nextIcons;
        tray.Icon = indicators.GetValueOrDefault(currentIndicatorKey) ?? indicators["Off"];
        foreach (var old in previous.Values) old.Dispose();
    }

    private void TryPlayDisconnectSound()
    {
        if (soak is not null || settings.QuietMode || !settings.SoundAlertsEnabled) return;
        var now = DateTimeOffset.UtcNow;
        if ((now - lastDisconnectSoundAt).TotalSeconds < 3) return;
        lastDisconnectSoundAt = now;
        SoundCue.PlayDisconnect(settings.DisconnectSound, settings.SoundVolumePercent, settings.DisconnectSoundPath);
    }

    private void OnPopupDragged(Point movedTo)
    {
        settings.PopupPosition = "Custom";
        settings.PopupCustomX = movedTo.X;
        settings.PopupCustomY = movedTo.Y;
        Save();
    }

    private void RebuildGridMenu()
    {
        var lang = settings.Language;
        foreach (var old in gridMenu.Items.Cast<ToolStripItem>().ToArray()) old.Dispose();
        gridMenu.Items.Clear();
        gridMenu.Items.Add(Strings.T("Use Manually", lang), null, (_, _) => Manual());
        gridMenu.Items.Add(Strings.T("Switch to Next Best (Ctrl+N)", lang), null, (_, _) => SwitchNextBest());
        gridMenu.Items.Add(Strings.T("Run Speed Test Now", lang), null, (_, _) => RunSpeedNow());
        gridMenu.Items.Add(Strings.T("Check Public IP", lang), null, (_, _) => CheckSelectedPublicIp());
        gridMenu.Items.Add(Strings.T("Inspect & Diagnose", lang), null, (_, _) => ShowDiagnostics(Selected()?.Adapter.Id));
        gridMenu.Items.Add(new ToolStripSeparator());
        gridMenu.Items.Add(Strings.T("Move Up in Priority", lang), null, (_, _) => MovePriority(-1));
        gridMenu.Items.Add(Strings.T("Move Down in Priority", lang), null, (_, _) => MovePriority(1));
        gridMenu.Items.Add(new ToolStripSeparator());
        gridMenu.Items.Add(Strings.T("Rename…", lang), null, (_, _) => Rename());
        gridMenu.Items.Add(Strings.T("Set Data Cap (MB)…", lang), null, (_, _) => SetDataCap());
        gridMenu.Items.Add(Strings.T("Exclude / Include", lang), null, (_, _) => ChangeAdapter(options => options with { Excluded = !options.Excluded }));
        gridMenu.Items.Add(Strings.T("Toggle Speed Test", lang), null, (_, _) => ChangeAdapter(options => options with { DisableSpeed = !options.DisableSpeed }));
        ThemePalette.StyleMenu(gridMenu, palette);
    }

    private void RebuildToolsMenu()
    {
        var lang = settings.Language;
        foreach (var old in toolsMenu.Items.Cast<ToolStripItem>().ToArray()) old.Dispose();
        toolsMenu.Items.Clear();
        toolsMenu.Items.Add($"{Strings.T("Schedules…", lang)}   (Ctrl+L)", null, (_, _) => ShowSchedules());
        toolsMenu.Items.Add($"{Strings.T("Connection Names…", lang)}   (F2)", null, (_, _) => ShowConnectionNames());
        toolsMenu.Items.Add($"{Strings.T("Diagnostics", lang)}   (Ctrl+D)", null, (_, _) => ShowDiagnostics(Selected()?.Adapter.Id));
        toolsMenu.Items.Add($"{Strings.T("Switch History", lang)}   (Ctrl+H)", null, (_, _) => ShowHistory());
        toolsMenu.Items.Add(new ToolStripSeparator());
        toolsWidgetItem = new ToolStripMenuItem($"{Strings.T("Floating Mini Widget", lang)}   (Ctrl+M)", null, (_, _) => ToggleMiniWidget()) { Checked = showMiniWidget };
        toolsMenu.Items.Add(toolsWidgetItem);
        toolsMenu.Items.Add(Strings.T("Check for Updates…", lang), null, (_, _) => ShowUpdater());
        ThemePalette.StyleMenu(toolsMenu, palette);
    }

    private void ApplyLocalization()
    {
        var lang = settings.Language;
        Strings.CurrentLanguage = lang;
        settingsButton.Text = Strings.T("Settings", lang);
        restoreButton.Text = Strings.T("Restore", lang);
        armButton.Text = Strings.T("Enable Switching", lang);
        toggle.Text = Strings.T(paused ? "Resume" : "Pause", lang);
        downloadsButton.Text = Strings.T("Downloads", lang);
        insightsButton.Text = Strings.T("Insights", lang);
        toolsButton.Text = Strings.T("Tools ▾", lang);
        manualButton.Text = Strings.T("Use Manually", lang);
        renameButton.Text = Strings.T("Rename", lang);
        inspectButton.Text = Strings.T("Inspect", lang);
        moreButton.Text = Strings.T("More ▾", lang);

        modeBar.SetLabels(Strings.T("Smart Auto", lang), Strings.T("Priority", lang), Strings.T("Manual", lang));
        foreach (DataGridViewColumn col in grid.Columns)
            col.HeaderText = Strings.T(col.Name, lang);
        grid.EmptyMessage = Strings.T(paused ? "Monitoring paused — click Resume to continue."
            : snapshot is null ? "Scanning physical network interfaces…"
            : "No physical network adapters detected.", lang);

        RebuildGridMenu();
        RebuildToolsMenu();

        trayOpenPanel.Text = Strings.T("Open Quick Panel", lang);
        trayOpenMain.Text = Strings.T("Open NetSwitch", lang);
        traySwitchTo.Text = Strings.T("Switch To", lang);
        trayNextBest.Text = Strings.T("Switch to Next Best", lang);
        trayWidget.Text = Strings.T("Floating Mini Widget", lang);
        trayModeMenu.Text = Strings.T("Switching Mode", lang);
        foreach (var (mode, item) in trayModes)
            item.Text = Strings.T(ModeName(mode), lang);
        trayToggle.Text = Strings.T(paused ? "Resume" : "Pause", lang);
        trayToolsMenu.Text = Strings.T("Tools & More", lang);
        trayDownloads.Text = Strings.T("Download Manager", lang);
        traySchedules.Text = Strings.T("Schedules…", lang);
        trayNames.Text = Strings.T("Connection Names…", lang);
        trayUpdates.Text = Strings.T("Check for Updates…", lang);
        trayDiagnostics.Text = Strings.T("Diagnostics", lang);
        trayRestore.Text = Strings.T("Restore Original Settings", lang);
        trayExit.Text = Strings.T("Exit", lang);

        tips.SetToolTip(versionTag, Strings.T("Click to check for updates or install a new version", lang));
        tips.SetToolTip(renameButton, Strings.T("Rename selected connection (F2)", lang));
        tips.SetToolTip(checkNowButton, Strings.T("Run an immediate probe cycle now (F5)", lang));
        tips.SetToolTip(toggle, Strings.T("Pause or resume background connection monitoring", lang));
        tips.SetToolTip(downloadsButton, Strings.T("Multi-WAN Download Manager — combine all connections for faster downloads (Ctrl+J)", lang));
        tips.SetToolTip(insightsButton, Strings.T("App usage reports, 24h uptime, DNS benchmark, bufferbloat & quality optimizer (Ctrl+I)", lang));
        tips.SetToolTip(toolsButton, Strings.T("Tools & More", lang));
        tips.SetToolTip(settingsButton, Strings.T("Configure presets, thresholds, and appearance (Ctrl+,)", lang));
        tips.SetToolTip(armButton, Strings.T("Approve Administrator access to let NetSwitch manage Windows routing metrics", lang));
        tips.SetToolTip(restoreButton, Strings.T("Restore original Windows route & interface metrics and disable switching", lang));
        tips.SetToolTip(moveUpButton, Strings.T("Move selected connection higher in Priority order (Alt+Up)", lang));
        tips.SetToolTip(moveDownButton, Strings.T("Move selected connection lower in Priority order (Alt+Down)", lang));
        tips.SetToolTip(manualButton, Strings.T("Switch immediately to this connection (requires Switching enabled)", lang));
        tips.SetToolTip(inspectButton, Strings.T("Inspect live probes and diagnostics for the selected connection", lang));
        tips.SetToolTip(moreButton, Strings.T("Speed test, public IP check, data cap, rename, exclude, and more", lang));

        sparkline.RefreshLocalization();
        lastTrayMenuSignature = "";
        RebuildTraySwitchMenu();
        if (flyout is { IsDisposed: false }) flyout.ApplyLocalization();
        if (miniWidget is { IsDisposed: false }) miniWidget.ApplyLocalization();
        if (snapshot is not null) Render();
    }

    private void SyncGlobalHotkey()
    {
        if (soak is not null || !IsHandleCreated) return;
        if (settings.GlobalHotkeyEnabled)
            GlobalHotkeyHelper.TryRegister(Handle, settings.GlobalHotkey);
        else
            GlobalHotkeyHelper.Unregister(Handle);
    }

    private void SyncDownloadCatcher()
    {
        if (soak is not null || !IsHandleCreated) return;
        if (settings.MultiWanDownloaderEnabled && settings.DownloadSuggestionEnabled)
            downloadCatcher.Register(Handle);
        else
            downloadCatcher.Unregister();
    }

    private void ShowDownloads(string? initialNewUrl = null)
    {
        if (!settings.MultiWanDownloaderEnabled) return;
        try
        {
            if (downloadDialog is null || downloadDialog.IsDisposed)
            {
                downloadDialog = new DownloadManagerDialog(
                    downloadManager,
                    () => snapshot?.Networks.Select(n => n.Adapter).ToArray() ?? [],
                    DisplayName,
                    settings.DeepCopy(),
                    IsDark())
                {
                    OnSlowModeChanged = enabled => { settings.DownloadSlowMode = enabled; Save(); }
                };
                downloadDialog.Show(this);
            }
            else
            {
                downloadDialog.Show();
                downloadDialog.Activate();
            }
            if (!string.IsNullOrWhiteSpace(initialNewUrl))
                downloadDialog.OpenNewDownloadDialog(initialNewUrl);
        }
        catch (Exception error) { status = $"Download Manager error: {error.Message}"; }
    }

    private void HandleClipboardUpdate()
    {
        if (soak is not null || settings.QuietMode || !settings.MultiWanDownloaderEnabled || !settings.DownloadSuggestionEnabled)
            return;
        var suggestion = downloadCatcher.InspectClipboard(settings.DownloadExcludedDomains);
        if (suggestion is null) return;

        var eligible = snapshot?.Networks.Where(n => n.Adapter.Physical && n.Adapter.Eligible && downloadManager.IsAdapterEnabled(n.Adapter.Id)).ToArray() ?? [];
        var names = eligible.Length > 0 ? string.Join(" + ", eligible.Take(3).Select(n => DisplayName(n.Adapter))) : "System / Proxy";

        downloadSuggestToast ??= new DownloadSuggestToast();
        downloadSuggestToast.ApplyTheme(palette);
        var avoid = switchToast is { IsDisposed: false, Visible: true } ? switchToast.Bounds : (Rectangle?)null;
        downloadSuggestToast.ConfigureLayout(settings, avoid, OnPopupDragged);
        downloadSuggestToast.ShowSuggestion(
            suggestion,
            eligible.Length,
            names,
            fast =>
            {
                downloadManager.Enqueue(fast.Url, null, fast.FileName, null, startImmediately: true);
                ShowDownloads();
            },
            cfg =>
            {
                Open();
                ShowDownloads(cfg.Url);
            });
    }

    private void ToggleQuietMode()
    {
        settings.QuietMode = !settings.QuietMode;
        Save();
        status = Strings.T(settings.QuietMode ? "Quiet Mode enabled — notifications & sounds silenced." : "Quiet Mode disabled.", settings.Language);
        DrawSummary();
    }

    private void ShowInsights()
    {
        try
        {
            using var dialog = new InsightsDialog(
                settings.DeepCopy(),
                snapshot,
                usageStore,
                appUsageStore,
                uptimeTracker,
                gatewayResults,
                portalResults,
                proxyHealth,
                events,
                DisplayName,
                IsDark(),
                soak is null ? ResetUsageStores : null);
            dialog.ShowDialog(this);
        }
        catch (Exception error) { status = $"Insights error: {error.Message}"; }
    }

    private void ResetUsageStores()
    {
        usageStore.Clear();
        appUsageStore.Clear();
        PersistAnalytics(force: true);
    }

    private async Task UndoLastSwitch(string targetId)
    {
        if (busy || !armed || paused) return;
        manualSwitch = SwitchTo(targetId, "Undo switch", notify: false);
        if (await manualSwitch)
            next = DateTimeOffset.UtcNow.AddSeconds(Math.Max(settings.IntervalSeconds, 12));
    }

    private void RecordAnalyticsAndAuxChecks(MonitorSnapshot result, Settings options, bool readPaused, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var dt = Math.Max(1.0, (now - lastCycleCompletedAt).TotalSeconds);
        lastCycleCompletedAt = now;

        foreach (var item in result.Networks)
        {
            var id = item.Adapter.Id;
            if (options.UptimeHistoryEnabled && !readPaused)
                uptimeTracker.Record(id, item.Quality?.Status, item.Adapter.Up, now);

            if (item.Traffic is { } tr)
            {
                long dRx = 0, dTx = 0;
                if (lastRecordedSession.TryGetValue(id, out var prev))
                {
                    dRx = tr.SessionRxBytes >= prev.Rx ? tr.SessionRxBytes - prev.Rx : tr.SessionRxBytes;
                    dTx = tr.SessionTxBytes >= prev.Tx ? tr.SessionTxBytes - prev.Tx : tr.SessionTxBytes;
                }
                lastRecordedSession[id] = (tr.SessionRxBytes, tr.SessionTxBytes);

                if (options.PersistentTrafficEnabled && (dRx > 0 || dTx > 0))
                    usageStore.Record(id, DisplayName(item.Adapter), dRx, dTx, now);

                if (id == result.Active && options.AppUsageTrackingEnabled && (dRx > 0 || dTx > 0))
                {
                    var perApp = processTraffic.AttributeTraffic(dRx, dTx);
                    foreach (var (appName, (aRx, aTx)) in perApp)
                        appUsageStore.Record(id, DisplayName(item.Adapter), appName, aRx, aTx, now);

                    if (soak is null && !options.QuietMode && options.BackgroundSpikeAlertEnabled)
                    {
                        var spike = spikeDetector.Evaluate(DisplayName(item.Adapter), perApp, dt, options.SpikeAlertMbPerSec, now);
                        if (spike is not null)
                        {
                            tray.ShowBalloonTip(4000, "NetSwitch Traffic Spike",
                                $"{spike.AppName} is using {spike.MbPerSec:0.#} MB/s on {spike.AdapterName}.", ToolTipIcon.Warning);
                        }
                    }
                }
            }
        }

        // Location Profile auto-matching (when enabled)
        if (soak is null && options.LocationProfilesEnabled && options.LocationProfiles.Count > 0)
        {
            var activeItem = result.Networks.FirstOrDefault(n => n.Adapter.Id == result.Active);
            var gw = activeItem?.Adapter.Routes.FirstOrDefault(r => r.Key.Family == 2)?.Key.Gateway;
            var matched = LocationProfileMatcher.Match(options.LocationProfiles, activeItem?.Adapter.NetworkName, gw);
            if (matched is not null && !string.Equals(matched.Name, lastAppliedLocationProfile, StringComparison.OrdinalIgnoreCase))
            {
                lastAppliedLocationProfile = matched.Name;
                settings = matched.PresetName.ToLowerInvariant() switch
                {
                    "fastfailover" => SettingsPresets.FastFailover(settings),
                    "ultrastable" => SettingsPresets.UltraStable(settings),
                    "lowdata" => SettingsPresets.LowData(settings),
                    _ => SettingsPresets.Balanced(settings)
                };
                Save();
                status = $"Location Profile '{matched.Name}' applied ({matched.PresetName}).";
            }
        }

        // Lightweight background auxiliary checks every 15s (non-blocking)
        if (soak is null && !readPaused && (now - lastAuxCheckAt).TotalSeconds >= 15)
        {
            lastAuxCheckAt = now;
            _ = RunAuxiliaryChecksAsync(result, options, ct);
        }

        PersistAnalytics(force: false);
    }

    private async Task RunAuxiliaryChecksAsync(MonitorSnapshot result, Settings options, CancellationToken ct)
    {
        try
        {
            if (options.GatewayCheckEnabled)
            {
                foreach (var n in result.Networks.Where(n => n.Adapter.Up))
                {
                    var gw = await NetworkTools.PingGatewayAsync(n.Adapter, 900, ct).ConfigureAwait(false);
                    gatewayResults[n.Adapter.Id] = gw;
                }
            }
            if (options.CaptivePortalCheckEnabled)
            {
                foreach (var n in result.Networks.Where(n => n.Adapter.Eligible))
                {
                    if (n.Quality is { Https: false })
                        portalResults[n.Adapter.Id] = await NetworkTools.CheckCaptivePortalAsync(n.Adapter, 2000, ct).ConfigureAwait(false);
                    else
                        portalResults[n.Adapter.Id] = new CaptivePortalResult(false, null);
                }
            }
            if (options.ProxyHealthCheckEnabled && result.Overlay)
                proxyHealth = await NetworkTools.CheckProxyHealthAsync(options, true, ct).ConfigureAwait(false);
            else if (!result.Overlay)
                proxyHealth = null;

            // Smart Auto-DNS failover when HTTPS works on active adapter but DNS repeatedly times out
            if (options.AutoDnsFailoverEnabled && armed && Program.Elevated &&
                result.Networks.FirstOrDefault(n => n.Adapter.Id == result.Active) is { } activeItem &&
                activeItem.Quality is { } aq)
            {
                var id = activeItem.Adapter.Id;
                if (aq.Https == true && aq.Dns == false)
                {
                    var streak = dnsFailStreak.AddOrUpdate(id, 1, (_, c) => c + 1);
                    var now = DateTimeOffset.UtcNow;
                    if (streak >= 2 && (!lastAutoDnsAt.TryGetValue(id, out var lastAt) || (now - lastAt).TotalMinutes >= 5))
                    {
                        lastAutoDnsAt[id] = now;
                        dnsFailStreak[id] = 0;
                        var candidates = DnsCatalog.Presets.Where(p => p.Category == "General").ToArray();
                        var bench = await NetworkTools.BenchmarkDnsAsync(activeItem.Adapter, candidates, options.TimeoutMs, ct).ConfigureAwait(false);
                        if (bench.FirstOrDefault(r => r.Reachable) is { } fastest)
                        {
                            var (ok, msg) = NetworkTools.ApplyAdapterDns(activeItem.Adapter, fastest.Preset);
                            if (ok && IsHandleCreated && !IsDisposed)
                            {
                                BeginInvoke(() =>
                                {
                                    status = $"Auto-DNS failover: {msg}";
                                    Log(DisplayName(activeItem.Adapter), $"Auto-DNS → {fastest.Preset.Name} ({fastest.AvgMs:0} ms)");
                                    DrawSummary();
                                });
                            }
                        }
                    }
                }
                else if (aq.Dns == true)
                {
                    dnsFailStreak[id] = 0;
                }
            }
        }
        catch { }
    }

    private void PersistAnalytics(bool force)
    {
        if (soak is not null) return;
        var now = DateTimeOffset.UtcNow;
        if (!force && (now - lastPersistAt).TotalSeconds < 60) return;
        lastPersistAt = now;
        try
        {
            usageStore.Prune(now);
            appUsageStore.Prune(now);
            JsonFile.Write(Preferences.UsageHistory, usageStore.Export());
            JsonFile.Write(Preferences.AppUsage, appUsageStore.Export());
            JsonFile.Write(Preferences.UptimeHistory, uptimeTracker.Export());
        }
        catch { }
    }

    private static T? SafeRead<T>(string path) where T : class
    {
        try { return JsonFile.Read<T>(path); }
        catch { return null; }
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
        if (message.Msg == GlobalHotkeyHelper.WmHotkey && message.WParam.ToInt32() == GlobalHotkeyHelper.HotkeyId)
        {
            SwitchNextBest();
            return;
        }
        if (message.Msg == DownloadCatcher.WmClipboardUpdate)
        {
            HandleClipboardUpdate();
            return;
        }
        base.WndProc(ref message);
        const int WmSettingChange = 0x001A;
        if (message.Msg == WmSettingChange && settings?.Theme == "Follow System" && IsDark() != currentDark)
            Theme();
    }

    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint msg, uint action, IntPtr changeInfo);

    private void Open()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (WindowState != FormWindowState.Maximized) Bounds = ThemePalette.ClampToScreen(Bounds);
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
        PersistAnalytics(force: true);
        GlobalHotkeyHelper.Unregister(Handle);
        downloadCatcher.Unregister();
        UiAnimator.CancelAll();
        clock.Dispose();
        monitor.Dispose();
        downloadManager.Dispose();
        tips.Dispose();
        flyout?.Dispose();
        miniWidget?.Dispose();
        switchToast?.Dispose();
        downloadSuggestToast?.Dispose();
        downloadDialog?.Dispose();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Dispose();
        gridMenu.Dispose();
        toolsMenu.Dispose();
        foreach (var icon in indicators.Values) icon.Dispose();
        appIcon?.Dispose();
        titleFont.Dispose();
        versionFont.Dispose();
        gridHeaderFont.Dispose();
        gridBoldFont.Dispose();
        gridSubFont.Dispose();
        badgeFont.Dispose();
        noticeFont.Dispose();
        base.OnFormClosing(e);
    }
}
