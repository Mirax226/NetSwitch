using NetSwitch.Core;

namespace NetSwitch;

internal sealed class SettingsDialog : Form
{
    private readonly ThemePalette palette;
    private readonly string uiLang;
    private Settings choices;
    private readonly List<ProbeTarget> targetList;
    private int? stagedPopupX;
    private int? stagedPopupY;
    private bool syncingPopupScale;
    private SwitchToast? previewToast;

    private string T(string key) => Strings.T(key, uiLang);
    private string F(string key, params object[] args) => Strings.FL(key, uiLang, args);

    private readonly ToggleSwitch startupSwitch = new();
    private readonly ToggleSwitch elevatedStartupSwitch = new();
    private readonly ToggleSwitch notifySwitch = new();
    private readonly ToggleSwitch flClashSwitch = new();
    private readonly ToggleSwitch autoUpdateSwitch = new();
    private readonly ToggleSwitch autoInstallUpdateSwitch = new();
    private readonly ToggleSwitch speedEnabledSwitch = new();
    private readonly SegmentedBar themeBar = new("Follow System", "Dark", "Light");
    private readonly SegmentedBar langBar = new("English", "فارسی");
    private readonly SegmentedBar trayStyleBar = new("Brand + Dot", "Status Color");

    // Feature & Automation toggles (all default ON)
    private readonly ToggleSwitch gatewayCheckSwitch = new();
    private readonly ToggleSwitch captivePortalSwitch = new();
    private readonly ToggleSwitch proxyHealthSwitch = new();
    private readonly ToggleSwitch autoDnsFailoverSwitch = new();
    private readonly ToggleSwitch undoToastSwitch = new();
    private readonly ToggleSwitch soundAlertsSwitch = new();
    private readonly ComboBox soundPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly TextBox txtSoundPath = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly FluentSlider volumeSlider = new() { Minimum = 0, Maximum = 100, Step = 5, Value = 70, UnitSuffix = "%", Width = 190 };
    private readonly ComboBox popupPositionPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly SegmentedBar popupSizeBar = new("Compact", "Medium", "Large");
    private readonly FluentSlider popupScaleSlider = new() { Minimum = 80, Maximum = 150, Step = 5, Value = 100, UnitSuffix = "%", Width = 190 };
    private readonly ToggleSwitch persistentTrafficSwitch = new();
    private readonly ToggleSwitch appUsageSwitch = new();
    private readonly ToggleSwitch spikeAlertSwitch = new();
    private readonly ToggleSwitch uptimeHistorySwitch = new();
    private readonly ToggleSwitch globalHotkeySwitch = new();
    private readonly ComboBox hotkeyPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly ToggleSwitch widgetEdgeSnapSwitch = new();
    private readonly ToggleSwitch widgetHideFullscreenSwitch = new();
    private readonly ToggleSwitch locationProfilesSwitch = new();
    private readonly ToggleSwitch schedulesEnabledSwitch = new();
    private readonly ToggleSwitch switchHooksSwitch = new();
    private readonly ToggleSwitch multiWanDownloaderSwitch = new();
    private readonly ToggleSwitch downloadSuggestSwitch = new();
    private readonly TextBox txtSwitchHook = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox txtWatchlist = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox txtLocationProfiles = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox txtDownloadFolder = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox txtDownloadExcluded = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };

    private readonly FluentStepper numInterval = Stepper(2, 300, 1, 0, "s");
    private readonly FluentStepper numTimeout = Stepper(200, 10000, 100, 0, "ms");
    private readonly FluentStepper numMinSamples = Stepper(1, 30, 1, 0, "");
    private readonly FluentStepper numOffline = Stepper(1, 30, 1, 0, "");
    private readonly FluentStepper numPoor = Stepper(1, 30, 1, 0, "");
    private readonly FluentStepper numRecovery = Stepper(1, 30, 1, 0, "");
    private readonly FluentStepper numCooldown = Stepper(0, 3600, 5, 0, "s");
    private readonly FluentStepper numPoorLatency = Stepper(20, 4000, 25, 0, "ms");
    private readonly FluentStepper numPoorLoss = Stepper(1, 100, 5, 0, "%");
    private readonly FluentStepper numMinMbps = Stepper(0, 1000, 0.1m, 1, "Mb/s");
    private readonly FluentStepper numScoreMargin = Stepper(1, 100, 1, 0, "pts");
    private readonly FluentStepper numSpeedInterval = Stepper(30, 3600, 15, 0, "s");
    private readonly FluentStepper numSpeedKb = Stepper(8, 1024, 32, 0, "KB");
    private readonly FluentStepper numUndoSeconds = Stepper(3, 60, 1, 0, "s");
    private readonly FluentStepper numSpikeMb = Stepper(0.5m, 500, 0.5m, 1, "MB/s");
    private readonly FluentStepper numDlStreams = Stepper(1, 16, 1, 0, "streams");
    private readonly FluentStepper numDlConcurrent = Stepper(1, 8, 1, 0, "files");
    private readonly FluentStepper numDlSpeedLimit = Stepper(0, 500, 0.5m, 1, "MB/s");

    private readonly SmoothGrid targetsGrid = new() { Dock = DockStyle.Fill };
    private readonly TextBox txtSpeedUrl = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox txtSpeedV4 = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox txtSpeedV6 = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly Label validationLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label presetStatusLabel = new() { AutoSize = true };

    private readonly Font titleFont = new("Segoe UI Bold", 14.5f, FontStyle.Bold);
    private readonly Font sectionFont = new("Segoe UI Semibold", 9.5f);
    private readonly Font rowTitleFont = new("Segoe UI Semibold", 9f);
    private readonly Font descFont = new("Segoe UI", 8.25f);
    private readonly Font gridHeaderFont = new("Segoe UI Semibold", 8.75f);
    private readonly Icon? dialogIcon;

    internal Settings? Value { get; private set; }
    internal bool StartWithWindows => startupSwitch.Checked;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action? OnOpenConnectionNames { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action? OnOpenSchedules { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action? OnOpenUpdater { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int IntervalSecondsValue
    {
        get => (int)numInterval.Value;
        set => numInterval.Value = Math.Clamp(value, numInterval.Minimum, numInterval.Maximum);
    }

    internal SettingsDialog(Settings settings, bool startWithWindows, bool dark)
    {
        choices = settings.DeepCopy();
        uiLang = choices.Language;
        targetList = choices.Targets.Select(t => t with { }).ToList();
        palette = ThemePalette.For(dark);

        Text = T("NetSwitch Settings");
        dialogIcon = BrandIcons.LoadAppIcon();
        if (dialogIcon is not null) Icon = dialogIcon;
        Font = new("Segoe UI", 9.25f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        DoubleBuffered = true;

        ThemePalette.FitToScreen(this, 780, 640, 620, 500);
        startupSwitch.Checked = startWithWindows;

        ApplyLocalizedLabels();
        Build();
        LoadValuesFrom(choices);
        ValidateLive();
    }

    private void ApplyLocalizedLabels()
    {
        startupSwitch.Text = T("Start NetSwitch with Windows");
        elevatedStartupSwitch.Text = T("Seamless Administrator startup task (no UAC prompt on login)");
        notifySwitch.Text = T("Show desktop notification on automatic switch");
        flClashSwitch.Text = T("FlClash / Proxy TUN compatibility (manage InterfaceMetric)");
        autoUpdateSwitch.Text = T("Automatically check for updates on startup");
        autoInstallUpdateSwitch.Text = T("Auto-download and install updates automatically");
        speedEnabledSwitch.Text = T("Enable periodic download speed tests");
        themeBar.SetLabels(T("Follow System"), T("Dark"), T("Light"));
        trayStyleBar.SetLabels(T("Brand + Dot"), T("Status Color"));
        popupSizeBar.SetLabels(T("Compact"), T("Medium"), T("Large"));

        gatewayCheckSwitch.Text = T("Gateway vs ISP separation (ping local router)");
        captivePortalSwitch.Text = T("Captive Portal detection (hotel / cafe login pages)");
        proxyHealthSwitch.Text = T("Proxy / TUN egress health monitoring");
        autoDnsFailoverSwitch.Text = T("Smart Auto-DNS failover when DNS times out");
        undoToastSwitch.Text = T("Interactive Undo Switch toast after switching");
        soundAlertsSwitch.Text = T("Subtle audio chimes on switch or outage");
        persistentTrafficSwitch.Text = T("Persistent daily & monthly traffic history");
        appUsageSwitch.Text = T("Per-application traffic usage tracking & reports");
        spikeAlertSwitch.Text = T("Background app traffic spike alerts");
        uptimeHistorySwitch.Text = T("24-hour uptime percentage & outage timeline");
        globalHotkeySwitch.Text = T("Global hotkey to switch to Next Best connection");
        widgetEdgeSnapSwitch.Text = T("Mini Widget magnetic snap to screen edges");
        widgetHideFullscreenSwitch.Text = T("Auto-hide Mini Widget during fullscreen apps & games");
        locationProfilesSwitch.Text = T("Location Profiles (auto-apply preset by SSID or Gateway)");
        schedulesEnabledSwitch.Text = T("Scheduled Internet Switching (time-based auto switch)");
        switchHooksSwitch.Text = T("Run custom command / script on network switch");
        multiWanDownloaderSwitch.Text = T("Enable Multi-WAN Download Manager (Plexo Engine — combine all networks)");
        downloadSuggestSwitch.Text = T("Suggest Multi-WAN download when copying file links");
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16, 14, 16, 14), ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 48)));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 50)));
        Controls.Add(root);

        // Header
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new(0, 0, 0, 6) };
        header.RowStyles.Add(new(SizeType.AutoSize));
        header.RowStyles.Add(new(SizeType.AutoSize));
        header.Controls.Add(new Label { Text = T("Settings"), AutoSize = true, Font = titleFont, ForeColor = palette.TextPrimary, Margin = new(0) });
        header.Controls.Add(new Label { Text = T("Tune failover behavior, appearance, and connectivity test destinations."), AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 1, 0, 0) });
        root.Controls.Add(header);

        // Fluent TabControl (4 tabs)
        var tabs = new FluentTabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildGeneralTab());
        tabs.TabPages.Add(BuildMonitoringTab());
        tabs.TabPages.Add(BuildFeaturesTab());
        tabs.TabPages.Add(BuildDestinationsTab());
        tabs.ApplyTheme(palette);
        root.Controls.Add(tabs);

        // Footer
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new(0, 6, 0, 0) };
        footer.ColumnStyles.Add(new(SizeType.Percent, 62));
        footer.ColumnStyles.Add(new(SizeType.Percent, 38));

        var leftBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new(0) };
        var resetAll = new RoundedButton { Text = T("Reset Defaults") };
        resetAll.ApplyTheme(palette);
        resetAll.Margin = new(0, 0, 6, 0);
        resetAll.Click += (_, _) =>
        {
            choices = new Settings { Mode = choices.Mode, Language = choices.Language, Priority = [.. choices.Priority], Adapters = new(choices.Adapters) };
            targetList.Clear();
            targetList.AddRange(choices.Targets.Select(t => t with { }));
            LoadValuesFrom(choices);
            presetStatusLabel.Text = T("Restored factory defaults.");
            ValidateLive();
        };
        var importBtn = new RoundedButton { Text = T("Import…") };
        importBtn.ApplyTheme(palette);
        importBtn.Margin = new(0, 0, 6, 0);
        importBtn.Click += (_, _) => ImportConfig();
        var exportBtn = new RoundedButton { Text = T("Export…") };
        exportBtn.ApplyTheme(palette);
        exportBtn.Click += (_, _) => ExportConfig();
        leftBtns.Controls.AddRange([resetAll, importBtn, exportBtn]);
        footer.Controls.Add(leftBtns, 0, 0);

        var rightBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new(0) };
        var cancel = new RoundedButton { Text = T("Cancel"), DialogResult = DialogResult.Cancel };
        cancel.ApplyTheme(palette);
        cancel.Margin = new(8, 0, 0, 0);
        var save = new RoundedButton { Text = T("Save Settings"), Variant = ButtonVariant.Primary };
        save.ApplyTheme(palette);
        save.Click += (_, _) => Save();
        rightBtns.Controls.AddRange([cancel, save]);
        footer.Controls.Add(rightBtns, 1, 0);

        AcceptButton = save;
        CancelButton = cancel;
        root.Controls.Add(footer);
    }

    private TabPage BuildGeneralTab()
    {
        var page = new TabPage(T("General & Presets")) { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(2, 10, 2, 4), AutoScroll = true };
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2 };
        stack.ColumnStyles.Add(new(SizeType.Percent, 100));

        // Quick Presets Card
        var presetCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 12), Margin = new(0, 0, 0, 12) };
        presetCard.ApplyTheme(palette);
        var presetLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 3, BackColor = palette.Surface };
        presetLayout.Controls.Add(new Label { Text = T("QUICK TUNING PROFILES"), AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 4) });
        presetLayout.Controls.Add(new Label { Text = T("Choose a one-click profile tailored to your connection stability, or customize values in the next tab."), AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 0, 0, 10) });

        var presetGrid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, BackColor = palette.Surface, Margin = new(0) };
        presetGrid.ColumnStyles.Add(new(SizeType.Percent, 50));
        presetGrid.ColumnStyles.Add(new(SizeType.Percent, 50));
        presetGrid.Controls.Add(PresetTile(T("Balanced (Recommended)"), T("5s checks • 3.5s timeout • 30s cooldown"), () => ApplyPreset("Balanced")), 0, 0);
        presetGrid.Controls.Add(PresetTile(T("Fast Failover"), T("3s checks • 2.4s timeout • quick switch"), () => ApplyPreset("FastFailover")), 1, 0);
        presetGrid.Controls.Add(PresetTile(T("Ultra-Stable (Anti-Flap)"), T("6s checks • 4.5s timeout • 60s cooldown"), () => ApplyPreset("UltraStable")), 0, 1);
        presetGrid.Controls.Add(PresetTile(T("Low Data / Metered"), T("10s checks • speed tests disabled"), () => ApplyPreset("LowData")), 1, 1);
        presetLayout.Controls.Add(presetGrid);

        presetStatusLabel.Font = descFont;
        presetStatusLabel.ForeColor = palette.Success;
        presetStatusLabel.Margin = new(0, 8, 0, 0);
        presetLayout.Controls.Add(presetStatusLabel);
        presetCard.Controls.Add(presetLayout);
        stack.Controls.Add(presetCard);

        // System & Appearance Card
        var sysCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 12), Margin = new(0) };
        sysCard.ApplyTheme(palette);
        var sysLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 9, BackColor = palette.Surface };
        sysLayout.Controls.Add(new Label { Text = T("SYSTEM & APPEARANCE"), UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 10) });

        var themeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = palette.Surface, Margin = new(0, 0, 0, 10) };
        themeRow.Controls.Add(new Label { Text = T("Theme:"), AutoSize = true, Margin = new(0, 6, 10, 0), ForeColor = palette.TextPrimary, Font = sectionFont });
        themeBar.ApplyTheme(palette);
        themeBar.Margin = new(0, 0, 18, 0);
        themeRow.Controls.Add(themeBar);
        themeRow.Controls.Add(new Label { Text = T("Language:"), AutoSize = true, Margin = new(0, 6, 10, 0), ForeColor = palette.TextPrimary, Font = sectionFont });
        langBar.ApplyTheme(palette);
        langBar.SelectedIndexChanged += (_, _) =>
        {
            var targetLang = langBar.SelectedIndex == 1 ? "فارسی" : "English";
            if (!string.Equals(targetLang, uiLang, StringComparison.Ordinal))
                presetStatusLabel.Text = Strings.T("Language will apply across all windows after clicking Save Settings.", targetLang);
        };
        themeRow.Controls.Add(langBar);
        sysLayout.Controls.Add(themeRow);

        var trayRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = palette.Surface, Margin = new(0, 0, 0, 10) };
        trayRow.Controls.Add(new Label { Text = T("Tray Icon:"), AutoSize = true, Margin = new(0, 6, 10, 0), ForeColor = palette.TextPrimary, Font = sectionFont });
        trayStyleBar.ApplyTheme(palette);
        trayRow.Controls.Add(trayStyleBar);
        sysLayout.Controls.Add(trayRow);

        foreach (var toggle in new[] { startupSwitch, elevatedStartupSwitch, notifySwitch, flClashSwitch, autoUpdateSwitch, autoInstallUpdateSwitch })
        {
            toggle.ApplyTheme(palette);
            toggle.Dock = DockStyle.Top;
            toggle.Margin = new(0, 2, 0, 6);
            sysLayout.Controls.Add(toggle);
        }
        var quickRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = palette.Surface, Margin = new(0, 4, 0, 6) };
        var namesBtn = new RoundedButton { Text = T("Connection Names…"), Variant = ButtonVariant.Default, Margin = new(0, 0, 8, 4) };
        var schedBtn = new RoundedButton { Text = T("Schedules…"), Variant = ButtonVariant.Default, Margin = new(0, 0, 8, 4) };
        var updBtn = new RoundedButton { Text = T("Check for Updates…"), Variant = ButtonVariant.Default, Margin = new(0, 0, 0, 4) };
        namesBtn.Click += (_, _) => OnOpenConnectionNames?.Invoke();
        schedBtn.Click += (_, _) => OnOpenSchedules?.Invoke();
        updBtn.Click += (_, _) => OnOpenUpdater?.Invoke();
        foreach (var b in new[] { namesBtn, schedBtn, updBtn }) { b.ApplyTheme(palette); quickRow.Controls.Add(b); }
        sysLayout.Controls.Add(quickRow);
        sysLayout.Controls.Add(new Label
        {
            Text = T("Tip: Keep FlClash / Proxy TUN compatibility enabled when using Mihomo, FlClash, or split-route TUN proxies."),
            AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(ThemePalette.Scale(this, 50), 0, 0, 0)
        });
        sysCard.Controls.Add(sysLayout);
        stack.Controls.Add(sysCard);

        page.Controls.Add(stack);
        return page;
    }

    private Panel PresetTile(string title, string subtitle, Action onClick)
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill, BackColor = palette.SurfaceAlt, Padding = new(10, 8, 10, 8),
            Margin = new(0, 0, 8, 8), Cursor = Cursors.Hand, Height = ThemePalette.Scale(this, 60)
        };
        var titleLbl = new Label { Text = title, Dock = DockStyle.Top, Font = sectionFont, ForeColor = palette.TextPrimary, BackColor = Color.Transparent, Cursor = Cursors.Hand, Height = ThemePalette.Scale(this, 22) };
        var subLbl = new Label { Text = subtitle, Dock = DockStyle.Fill, Font = descFont, ForeColor = palette.TextSecondary, BackColor = Color.Transparent, Cursor = Cursors.Hand };
        panel.Controls.Add(subLbl);
        panel.Controls.Add(titleLbl);
        void Trigger(object? _, EventArgs __) => onClick();
        panel.Click += Trigger;
        titleLbl.Click += Trigger;
        subLbl.Click += Trigger;
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(palette.Border, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        return panel;
    }

    internal void ApplyPreset(string name)
    {
        choices = name switch
        {
            "FastFailover" => SettingsPresets.FastFailover(choices),
            "UltraStable" => SettingsPresets.UltraStable(choices),
            "LowData" => SettingsPresets.LowData(choices),
            _ => SettingsPresets.Balanced(choices)
        };
        LoadValuesFrom(choices);
        presetStatusLabel.Text = F("Applied '{0}' profile. Click Save Settings to keep changes.", name);
        ValidateLive();
    }

    private TabPage BuildMonitoringTab()
    {
        var page = new TabPage(T("Monitoring & Failover")) { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(2, 10, 2, 4), AutoScroll = true };
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 3 };
        stack.ColumnStyles.Add(new(SizeType.Percent, 100));

        stack.Controls.Add(BuildSectionCard(T("PROBING & TIMING"),
            (T("Check Interval (seconds)"), T("How often NetSwitch probes each physical adapter."), numInterval),
            (T("Probe Timeout (ms)"), T("Max wait per HTTPS probe (must be less than Check Interval)."), numTimeout),
            (T("Minimum Valid Samples"), T("Samples required before automatic switching evaluates a link."), numMinSamples)));

        stack.Controls.Add(BuildSectionCard(T("FAILOVER SENSITIVITY"),
            (T("Offline Cycles"), T("Consecutive failed cycles before emergency failover."), numOffline),
            (T("Poor Quality Cycles"), T("Consecutive degraded cycles before leaving a poor link."), numPoor),
            (T("Recovery Cycles"), T("Consecutive healthy cycles required to trust a standby link."), numRecovery),
            (T("Switch Cooldown (seconds)"), T("Wait time between non-emergency switches to prevent flapping."), numCooldown)));

        var speedCard = BuildSectionCard(T("QUALITY & SPEED THRESHOLDS"),
            (T("Poor Latency (ms)"), T("Average latency at or above which a connection is degraded."), numPoorLatency),
            (T("Poor Probe Loss (%)"), T("Probe failure percentage that marks a cycle degraded."), numPoorLoss),
            (T("Minimum Speed (Mb/s)"), T("Download speed below which a connection is marked poor."), numMinMbps),
            (T("Smart Auto Score Margin"), T("Score advantage required to switch electively in Smart Auto."), numScoreMargin),
            (T("Speed Test Interval (sec)"), T("How often staggered speed tests run per adapter."), numSpeedInterval),
            (T("Speed Payload Size (KB)"), T("Lightweight download sample size (8–1024 KB)."), numSpeedKb));

        speedEnabledSwitch.ApplyTheme(palette);
        speedEnabledSwitch.Dock = DockStyle.Top;
        speedEnabledSwitch.Margin = new(0, 6, 0, 4);
        speedEnabledSwitch.CheckedChanged += (_, _) =>
        {
            numSpeedInterval.Enabled = speedEnabledSwitch.Checked;
            numSpeedKb.Enabled = speedEnabledSwitch.Checked;
        };
        speedCard.Controls[0].Controls.Add(speedEnabledSwitch);
        stack.Controls.Add(speedCard);

        page.Controls.Add(stack);
        return page;
    }

    private CardPanel BuildSectionCard(string title, params (string Label, string Description, FluentStepper Input)[] rows)
    {
        var card = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 10), Margin = new(0, 0, 0, 10) };
        card.ApplyTheme(palette);
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = rows.Length + 2, BackColor = palette.Surface };
        table.ColumnStyles.Add(new(SizeType.Percent, 100));
        table.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 148)));

        var heading = new Label { Text = title, UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 8) };
        table.Controls.Add(heading, 0, 0);
        table.SetColumnSpan(heading, 2);

        for (var i = 0; i < rows.Length; i++)
        {
            var (label, desc, input) = rows[i];
            var textStack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, BackColor = palette.Surface, Margin = new(0, 2, 10, 6) };
            textStack.Controls.Add(new Label { Text = label, UseMnemonic = false, AutoSize = true, ForeColor = palette.TextPrimary, Font = rowTitleFont, Margin = new(0) });
            textStack.Controls.Add(new Label { Text = desc, UseMnemonic = false, AutoSize = true, ForeColor = palette.TextSecondary, Font = descFont, Margin = new(0) });
            input.ApplyTheme(palette);
            input.Dock = DockStyle.Fill;
            input.Margin = new(0, 4, 0, 4);
            input.ValueChanged += (_, _) => ValidateLive();
            table.Controls.Add(textStack, 0, i + 1);
            table.Controls.Add(input, 1, i + 1);
        }

        card.Controls.Add(table);
        return card;
    }

    private TabPage BuildFeaturesTab()
    {
        var page = new TabPage(T("Features & Automation")) { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(2, 10, 2, 4), AutoScroll = true };
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 6 };
        stack.ColumnStyles.Add(new(SizeType.Percent, 100));

        // Card 1: Smart Network Checks & Feedback
        var netCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 10), Margin = new(0, 0, 0, 10) };
        netCard.ApplyTheme(palette);
        var netTable = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 7, BackColor = palette.Surface };
        netTable.ColumnStyles.Add(new(SizeType.Percent, 100));
        netTable.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 148)));
        var h1 = new Label { Text = T("SMART CHECKS & SWITCH FEEDBACK"), UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 8) };
        netTable.Controls.Add(h1, 0, 0); netTable.SetColumnSpan(h1, 2);

        void AddToggleRow(TableLayoutPanel tbl, int row, ToggleSwitch sw, Control? rightCtrl = null)
        {
            sw.ApplyTheme(palette);
            sw.Dock = DockStyle.Fill;
            sw.Margin = new(0, 2, 8, 4);
            tbl.Controls.Add(sw, 0, row);
            if (rightCtrl is not null)
            {
                if (rightCtrl is FluentStepper fs) fs.ApplyTheme(palette);
                rightCtrl.Dock = DockStyle.Fill;
                rightCtrl.Margin = new(0, 2, 0, 4);
                tbl.Controls.Add(rightCtrl, 1, row);
            }
            else tbl.SetColumnSpan(sw, 2);
        }

        AddToggleRow(netTable, 1, gatewayCheckSwitch);
        AddToggleRow(netTable, 2, captivePortalSwitch);
        AddToggleRow(netTable, 3, proxyHealthSwitch);
        AddToggleRow(netTable, 4, autoDnsFailoverSwitch);
        AddToggleRow(netTable, 5, undoToastSwitch, numUndoSeconds);
        AddToggleRow(netTable, 6, soundAlertsSwitch);
        netCard.Controls.Add(netTable);
        stack.Controls.Add(netCard);

        // Card 2: Disconnect Sound & Volume
        var soundCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 10), Margin = new(0, 0, 0, 10) };
        soundCard.ApplyTheme(palette);
        var soundLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 4, BackColor = palette.Surface };
        soundLayout.Controls.Add(new Label { Text = T("DISCONNECT SOUND & VOLUME"), UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 8) });

        StyleComboBox(soundPicker);
        soundPicker.Items.AddRange([
            new NamedChoice("SoftChime", T("Soft Chime")),
            new NamedChoice("DoubleBeep", T("Double Beep")),
            new NamedChoice("AlertPulse", T("Alert Pulse")),
            new NamedChoice("RadarPing", T("Radar Ping")),
            new NamedChoice("UrgentTone", T("Urgent Tone")),
            new NamedChoice("Custom", T("Custom WAV…")),
            new NamedChoice("None", T("Silent / None"))
        ]);

        var soundRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = palette.Surface, Margin = new(0, 0, 0, 6) };
        soundRow.Controls.Add(new Label { Text = T("Disconnect Sound:"), AutoSize = true, ForeColor = palette.TextPrimary, Font = rowTitleFont, Margin = new(0, 6, 8, 0) });
        soundPicker.Margin = new(0, 2, 12, 0);
        soundRow.Controls.Add(soundPicker);

        soundRow.Controls.Add(new Label { Text = T("Volume:"), AutoSize = true, ForeColor = palette.TextPrimary, Font = rowTitleFont, Margin = new(0, 6, 6, 0) });
        volumeSlider.ApplyTheme(palette);
        volumeSlider.Margin = new(0, 0, 10, 0);
        soundRow.Controls.Add(volumeSlider);

        var testSoundBtn = new RoundedButton { Text = T("Test Sound"), Variant = ButtonVariant.Default, Margin = new(0, 0, 0, 0) };
        testSoundBtn.ApplyTheme(palette);
        testSoundBtn.Click += (_, _) =>
        {
            var id = (soundPicker.SelectedItem as NamedChoice)?.Key ?? "SoftChime";
            SoundCue.PlayDisconnect(id, volumeSlider.Value, txtSoundPath.Text.Trim());
        };
        soundRow.Controls.Add(testSoundBtn);
        soundLayout.Controls.Add(soundRow);

        txtSoundPath.BackColor = palette.SurfaceAlt;
        txtSoundPath.ForeColor = palette.TextPrimary;
        var wavRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 1, BackColor = palette.Surface, Margin = new(0, 2, 0, 2) };
        wavRow.ColumnStyles.Add(new(SizeType.AutoSize));
        wavRow.ColumnStyles.Add(new(SizeType.Percent, 100));
        wavRow.ColumnStyles.Add(new(SizeType.AutoSize));
        wavRow.Controls.Add(new Label { Text = T("Custom WAV file:"), AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 6, 8, 0) }, 0, 0);
        wavRow.Controls.Add(txtSoundPath, 1, 0);
        var browseWavBtn = new RoundedButton { Text = T("Browse…"), Variant = ButtonVariant.Ghost, Margin = new(6, 0, 0, 0) };
        browseWavBtn.ApplyTheme(palette);
        browseWavBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Filter = "WAV Audio (*.wav)|*.wav", Title = T("Custom WAV…") };
            if (ofd.ShowDialog(this) == DialogResult.OK)
            {
                txtSoundPath.Text = ofd.FileName;
                SelectChoiceByKey(soundPicker, "Custom");
            }
        };
        wavRow.Controls.Add(browseWavBtn, 2, 0);
        soundPicker.SelectedIndexChanged += (_, _) =>
        {
            var isCustom = string.Equals((soundPicker.SelectedItem as NamedChoice)?.Key, "Custom", StringComparison.Ordinal);
            txtSoundPath.Enabled = isCustom;
            browseWavBtn.Enabled = isCustom;
        };
        soundLayout.Controls.Add(wavRow);
        soundCard.Controls.Add(soundLayout);
        stack.Controls.Add(soundCard);

        // Card 3: Popup Position & Size (Non-Focus-Stealing)
        var popupCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 10), Margin = new(0, 0, 0, 10) };
        popupCard.ApplyTheme(palette);
        var popupLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 4, BackColor = palette.Surface };
        popupLayout.Controls.Add(new Label { Text = T("POPUP POSITION & SIZE"), UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 8) });

        StyleComboBox(popupPositionPicker);
        popupPositionPicker.Items.AddRange([
            new NamedChoice("BottomRight", T("Bottom-Right")),
            new NamedChoice("BottomLeft", T("Bottom-Left")),
            new NamedChoice("TopRight", T("Top-Right")),
            new NamedChoice("TopLeft", T("Top-Left")),
            new NamedChoice("TopCenter", T("Top-Center")),
            new NamedChoice("BottomCenter", T("Bottom-Center")),
            new NamedChoice("Custom", T("Custom (Dragged)"))
        ]);

        var popRow1 = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = palette.Surface, Margin = new(0, 0, 0, 8) };
        popRow1.Controls.Add(new Label { Text = T("Popup Position:"), AutoSize = true, ForeColor = palette.TextPrimary, Font = rowTitleFont, Margin = new(0, 6, 8, 0) });
        popupPositionPicker.Margin = new(0, 2, 14, 0);
        popRow1.Controls.Add(popupPositionPicker);

        popRow1.Controls.Add(new Label { Text = T("Popup Size:"), AutoSize = true, ForeColor = palette.TextPrimary, Font = rowTitleFont, Margin = new(0, 6, 8, 0) });
        popupSizeBar.ApplyTheme(palette);
        popupSizeBar.SelectedIndexChanged += (_, _) =>
        {
            if (syncingPopupScale) return;
            syncingPopupScale = true;
            popupScaleSlider.Value = popupSizeBar.SelectedIndex switch { 0 => 85, 2 => 125, _ => 100 };
            syncingPopupScale = false;
        };
        popRow1.Controls.Add(popupSizeBar);
        popupLayout.Controls.Add(popRow1);

        var popRow2 = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = palette.Surface, Margin = new(0, 0, 0, 6) };
        popRow2.Controls.Add(new Label { Text = T("Scale:"), AutoSize = true, ForeColor = palette.TextPrimary, Font = rowTitleFont, Margin = new(0, 6, 8, 0) });
        popupScaleSlider.ApplyTheme(palette);
        popupScaleSlider.Margin = new(0, 0, 12, 0);
        popupScaleSlider.ValueChanged += (_, _) =>
        {
            if (syncingPopupScale) return;
            syncingPopupScale = true;
            popupSizeBar.SelectedIndex = popupScaleSlider.Value <= 92 ? 0 : popupScaleSlider.Value >= 115 ? 2 : 1;
            syncingPopupScale = false;
        };
        popRow2.Controls.Add(popupScaleSlider);

        var previewPopupBtn = new RoundedButton { Text = T("Preview Popup"), Variant = ButtonVariant.Default, Margin = new(0, 0, 8, 0) };
        previewPopupBtn.ApplyTheme(palette);
        previewPopupBtn.Click += (_, _) =>
        {
            previewToast ??= new SwitchToast(() => { });
            previewToast.ApplyTheme(palette);
            var staged = BuildCandidate();
            previewToast.ShowPreview(staged, movedPt =>
            {
                stagedPopupX = movedPt.X;
                stagedPopupY = movedPt.Y;
                SelectChoiceByKey(popupPositionPicker, "Custom");
            });
        };
        popRow2.Controls.Add(previewPopupBtn);

        var resetPopupBtn = new RoundedButton { Text = T("Reset Position"), Variant = ButtonVariant.Ghost };
        resetPopupBtn.ApplyTheme(palette);
        resetPopupBtn.Click += (_, _) =>
        {
            stagedPopupX = null;
            stagedPopupY = null;
            SelectChoiceByKey(popupPositionPicker, "BottomRight");
            syncingPopupScale = true;
            popupSizeBar.SelectedIndex = 1;
            popupScaleSlider.Value = 100;
            syncingPopupScale = false;
        };
        popRow2.Controls.Add(resetPopupBtn);
        popupLayout.Controls.Add(popRow2);

        popupLayout.Controls.Add(new Label
        {
            Text = T("Tip: Popups never steal focus from your active app or game. Drag any popup directly to set a custom position."),
            AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 2, 0, 0)
        });
        popupCard.Controls.Add(popupLayout);
        stack.Controls.Add(popupCard);

        // Card 4: Usage Analytics & Uptime
        var usageCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 10), Margin = new(0, 0, 0, 10) };
        usageCard.ApplyTheme(palette);
        var usageTable = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 5, BackColor = palette.Surface };
        usageTable.ColumnStyles.Add(new(SizeType.Percent, 100));
        usageTable.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 148)));
        var h2 = new Label { Text = T("USAGE ANALYTICS & UPTIME"), UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 8) };
        usageTable.Controls.Add(h2, 0, 0); usageTable.SetColumnSpan(h2, 2);
        AddToggleRow(usageTable, 1, persistentTrafficSwitch);
        AddToggleRow(usageTable, 2, appUsageSwitch);
        AddToggleRow(usageTable, 3, spikeAlertSwitch, numSpikeMb);
        AddToggleRow(usageTable, 4, uptimeHistorySwitch);
        usageCard.Controls.Add(usageTable);
        stack.Controls.Add(usageCard);

        // Card 5: Automation, Widget & Watchlist
        var autoCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 10), Margin = new(0, 0, 0, 6) };
        autoCard.ApplyTheme(palette);
        var autoTable = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 10, BackColor = palette.Surface };
        autoTable.ColumnStyles.Add(new(SizeType.Percent, 100));
        autoTable.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 148)));
        var h3 = new Label { Text = T("AUTOMATION, WIDGET & CUSTOM RULES"), UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 8) };
        autoTable.Controls.Add(h3, 0, 0); autoTable.SetColumnSpan(h3, 2);

        StyleComboBox(hotkeyPicker);
        hotkeyPicker.Items.AddRange(["Ctrl+Alt+N", "Ctrl+Alt+S", "Ctrl+Shift+N", "Ctrl+Shift+S"]);
        AddToggleRow(autoTable, 1, globalHotkeySwitch, hotkeyPicker);
        AddToggleRow(autoTable, 2, widgetEdgeSnapSwitch);
        AddToggleRow(autoTable, 3, widgetHideFullscreenSwitch);
        AddToggleRow(autoTable, 4, schedulesEnabledSwitch);
        AddToggleRow(autoTable, 5, locationProfilesSwitch);

        txtLocationProfiles.BackColor = palette.SurfaceAlt;
        txtLocationProfiles.ForeColor = palette.TextPrimary;
        var locRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, BackColor = palette.Surface, Margin = new(0, 0, 0, 6) };
        locRow.Controls.Add(new Label { Text = T("Location Rules (format: Name=SSID_or_Gateway=Preset, separated by ; e.g. Office=192.168.1.1=Balanced; Travel=iPhone=LowData)"), UseMnemonic = false, AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary });
        locRow.Controls.Add(txtLocationProfiles);
        autoTable.Controls.Add(locRow, 0, 6); autoTable.SetColumnSpan(locRow, 2);

        AddToggleRow(autoTable, 7, switchHooksSwitch);
        txtSwitchHook.BackColor = palette.SurfaceAlt;
        txtSwitchHook.ForeColor = palette.TextPrimary;
        var hookRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, BackColor = palette.Surface, Margin = new(0, 0, 0, 6) };
        hookRow.Controls.Add(new Label { Text = T("On-Switch Command (tokens: %ADAPTER%, %PREVIOUS%, %REASON%, %METERED%)"), UseMnemonic = false, AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary });
        hookRow.Controls.Add(txtSwitchHook);
        autoTable.Controls.Add(hookRow, 0, 8); autoTable.SetColumnSpan(hookRow, 2);

        txtWatchlist.BackColor = palette.SurfaceAlt;
        txtWatchlist.ForeColor = palette.TextPrimary;
        var watchRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, BackColor = palette.Surface, Margin = new(0) };
        watchRow.Controls.Add(new Label { Text = T("Custom Ping Watchlist (format: Name=Host:Port separated by ; e.g. Cloudflare=1.1.1.1:443; Google=8.8.8.8:443)"), UseMnemonic = false, AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary });
        watchRow.Controls.Add(txtWatchlist);
        autoTable.Controls.Add(watchRow, 0, 9); autoTable.SetColumnSpan(watchRow, 2);

        autoCard.Controls.Add(autoTable);
        stack.Controls.Add(autoCard);

        // Card 6: Multi-WAN Downloader (Plexo Engine)
        var dlCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 10), Margin = new(0, 10, 0, 6) };
        dlCard.ApplyTheme(palette);
        var dlTable = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 8, BackColor = palette.Surface };
        dlTable.ColumnStyles.Add(new(SizeType.Percent, 100));
        dlTable.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 148)));
        var h4 = new Label { Text = T("MULTI-WAN DOWNLOADER (PLEXO ENGINE)"), UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 8) };
        dlTable.Controls.Add(h4, 0, 0); dlTable.SetColumnSpan(h4, 2);

        AddToggleRow(dlTable, 1, multiWanDownloaderSwitch);
        AddToggleRow(dlTable, 2, downloadSuggestSwitch);

        void AddLabeledStepper(int row, string lbl, FluentStepper st)
        {
            st.ApplyTheme(palette);
            st.Dock = DockStyle.Fill;
            st.Margin = new(0, 2, 0, 4);
            dlTable.Controls.Add(new Label { Text = lbl, UseMnemonic = false, AutoSize = true, ForeColor = palette.TextPrimary, Margin = new(0, 7, 8, 4) }, 0, row);
            dlTable.Controls.Add(st, 1, row);
        }
        AddLabeledStepper(3, T("Parallel streams per network"), numDlStreams);
        AddLabeledStepper(4, T("Max concurrent downloads"), numDlConcurrent);
        AddLabeledStepper(5, T("Global speed limit (0 = unlimited)"), numDlSpeedLimit);

        txtDownloadFolder.BackColor = palette.SurfaceAlt;
        txtDownloadFolder.ForeColor = palette.TextPrimary;
        var dlFolderRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, BackColor = palette.Surface, Margin = new(0, 2, 0, 6) };
        dlFolderRow.ColumnStyles.Add(new(SizeType.Percent, 100));
        dlFolderRow.ColumnStyles.Add(new(SizeType.AutoSize));
        dlFolderRow.Controls.Add(new Label { Text = T("Default Download Folder (blank = Windows Downloads):"), UseMnemonic = false, AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary }, 0, 0);
        dlFolderRow.SetColumnSpan(dlFolderRow.Controls[0], 2);
        var dlBrowse = new RoundedButton { Text = T("Browse…"), Variant = ButtonVariant.Ghost, Margin = new(6, 0, 0, 0) };
        dlBrowse.ApplyTheme(palette);
        dlBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { SelectedPath = string.IsNullOrWhiteSpace(txtDownloadFolder.Text) ? Preferences.DefaultDownloadFolder : txtDownloadFolder.Text };
            if (fbd.ShowDialog(this) == DialogResult.OK) txtDownloadFolder.Text = fbd.SelectedPath;
        };
        dlFolderRow.Controls.Add(txtDownloadFolder, 0, 1);
        dlFolderRow.Controls.Add(dlBrowse, 1, 1);
        dlTable.Controls.Add(dlFolderRow, 0, 6); dlTable.SetColumnSpan(dlFolderRow, 2);

        txtDownloadExcluded.BackColor = palette.SurfaceAlt;
        txtDownloadExcluded.ForeColor = palette.TextPrimary;
        var dlExclRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, BackColor = palette.Surface, Margin = new(0) };
        dlExclRow.Controls.Add(new Label { Text = T("Excluded domains for download suggestions (comma-separated, e.g. example.com, internal.local):"), UseMnemonic = false, AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary });
        dlExclRow.Controls.Add(txtDownloadExcluded);
        dlTable.Controls.Add(dlExclRow, 0, 7); dlTable.SetColumnSpan(dlExclRow, 2);

        dlCard.Controls.Add(dlTable);
        stack.Controls.Add(dlCard);

        page.Controls.Add(stack);
        return page;
    }

    private TabPage BuildDestinationsTab()
    {
        var page = new TabPage(T("Test Destinations")) { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(2, 10, 2, 4) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 40)));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 106)));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 26)));

        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Url", HeaderText = T("HTTPS URL"), FillWeight = 36, SortMode = DataGridViewColumnSortMode.NotSortable });
        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "IPv4", HeaderText = "IPv4", FillWeight = 18, SortMode = DataGridViewColumnSortMode.NotSortable });
        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "IPv6", HeaderText = "IPv6", FillWeight = 22, SortMode = DataGridViewColumnSortMode.NotSortable });
        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Dns4", HeaderText = T("DNS v4"), FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Dns6", HeaderText = T("DNS v6"), FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        targetsGrid.RowTemplate.Height = ThemePalette.Scale(this, 34);
        targetsGrid.BackgroundColor = palette.Surface;
        targetsGrid.GridColor = palette.Border;
        targetsGrid.DefaultCellStyle.BackColor = palette.Surface;
        targetsGrid.DefaultCellStyle.ForeColor = palette.TextPrimary;
        targetsGrid.DefaultCellStyle.SelectionBackColor = palette.SelectionBack;
        targetsGrid.DefaultCellStyle.SelectionForeColor = palette.TextPrimary;
        targetsGrid.ColumnHeadersDefaultCellStyle.BackColor = palette.GridHeaderBack;
        targetsGrid.ColumnHeadersDefaultCellStyle.ForeColor = palette.TextSecondary;
        targetsGrid.ColumnHeadersDefaultCellStyle.SelectionBackColor = palette.GridHeaderBack;
        targetsGrid.ColumnHeadersDefaultCellStyle.SelectionForeColor = palette.TextSecondary;
        targetsGrid.ColumnHeadersDefaultCellStyle.Font = gridHeaderFont;
        targetsGrid.CellDoubleClick += (_, args) => { if (args.RowIndex >= 0) EditSelectedTarget(); };

        var gridCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(8), Margin = new(0, 0, 0, 6) };
        gridCard.ApplyTheme(palette);
        gridCard.Controls.Add(targetsGrid);
        layout.Controls.Add(gridCard);

        var targetBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, Margin = new(0) };
        var addBtn = new RoundedButton { Text = T("+ Add Target") };
        var editBtn = new RoundedButton { Text = T("Edit Selected") };
        var removeBtn = new RoundedButton { Text = T("Remove"), Variant = ButtonVariant.Danger };
        var resetBtn = new RoundedButton { Text = T("Reset Destinations") };
        addBtn.Click += (_, _) => AddTarget();
        editBtn.Click += (_, _) => EditSelectedTarget();
        removeBtn.Click += (_, _) => RemoveSelectedTarget();
        resetBtn.Click += (_, _) =>
        {
            var def = new Settings();
            targetList.Clear();
            targetList.AddRange(def.Targets.Select(t => t with { }));
            txtSpeedUrl.Text = def.SpeedUrl;
            txtSpeedV4.Text = def.SpeedIPv4;
            txtSpeedV6.Text = def.SpeedIPv6;
            RefreshTargetsGrid();
            ValidateLive();
        };
        foreach (var b in new[] { addBtn, editBtn, removeBtn, resetBtn })
        {
            b.ApplyTheme(palette);
            b.Margin = new(0, 2, 8, 2);
            targetBtns.Controls.Add(b);
        }
        layout.Controls.Add(targetBtns);

        var speedCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(12, 8, 12, 8), Margin = new(0, 4, 0, 4) };
        speedCard.ApplyTheme(palette);
        var speedGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2, BackColor = palette.Surface };
        speedGrid.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 84)));
        speedGrid.ColumnStyles.Add(new(SizeType.Percent, 55));
        speedGrid.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 76)));
        speedGrid.ColumnStyles.Add(new(SizeType.Percent, 45));
        speedGrid.RowStyles.Add(new(SizeType.Percent, 50));
        speedGrid.RowStyles.Add(new(SizeType.Percent, 50));

        foreach (var tb in new[] { txtSpeedUrl, txtSpeedV4, txtSpeedV6 })
        {
            tb.BackColor = palette.SurfaceAlt;
            tb.ForeColor = palette.TextPrimary;
            tb.TextChanged += (_, _) => ValidateLive();
        }
        speedGrid.Controls.Add(new Label { Text = T("Speed URL:"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = palette.TextSecondary }, 0, 0);
        speedGrid.Controls.Add(txtSpeedUrl, 1, 0);
        speedGrid.SetColumnSpan(txtSpeedUrl, 3);
        speedGrid.Controls.Add(new Label { Text = T("Speed IPv4:"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = palette.TextSecondary }, 0, 1);
        speedGrid.Controls.Add(txtSpeedV4, 1, 1);
        speedGrid.Controls.Add(new Label { Text = T("Speed IPv6:"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = palette.TextSecondary, Padding = new(0, 0, 6, 0) }, 2, 1);
        speedGrid.Controls.Add(txtSpeedV6, 3, 1);
        speedCard.Controls.Add(speedGrid);
        layout.Controls.Add(speedCard);

        validationLabel.Font = descFont;
        layout.Controls.Add(validationLabel);
        page.Controls.Add(layout);
        return page;
    }

    private void LoadValuesFrom(Settings source)
    {
        notifySwitch.Checked = source.NotifyOnSwitch;
        elevatedStartupSwitch.Checked = source.ElevatedStartupTask;
        flClashSwitch.Checked = source.FlClashCompatibility;
        autoUpdateSwitch.Checked = source.AutoCheckUpdatesEnabled;
        autoInstallUpdateSwitch.Checked = source.AutoInstallUpdatesEnabled;
        speedEnabledSwitch.Checked = source.SpeedEnabled;
        themeBar.SelectedIndex = source.Theme switch { "Dark" => 1, "Light" => 2, _ => 0 };
        langBar.SelectedIndex = string.Equals(source.Language, "فارسی", StringComparison.Ordinal) ? 1 : 0;
        trayStyleBar.SelectedIndex = string.Equals(source.TrayIconStyle, "StatusColor", StringComparison.Ordinal) ? 1 : 0;

        gatewayCheckSwitch.Checked = source.GatewayCheckEnabled;
        captivePortalSwitch.Checked = source.CaptivePortalCheckEnabled;
        proxyHealthSwitch.Checked = source.ProxyHealthCheckEnabled;
        autoDnsFailoverSwitch.Checked = source.AutoDnsFailoverEnabled;
        undoToastSwitch.Checked = source.SwitchUndoToastEnabled;
        soundAlertsSwitch.Checked = source.SoundAlertsEnabled;
        SelectChoiceByKey(soundPicker, source.DisconnectSound);
        txtSoundPath.Text = source.DisconnectSoundPath;
        volumeSlider.Value = Math.Clamp(source.SoundVolumePercent, 0, 100);
        SelectChoiceByKey(popupPositionPicker, source.PopupPosition);
        syncingPopupScale = true;
        popupSizeBar.SelectedIndex = source.PopupSize switch { "Compact" => 0, "Large" => 2, _ => 1 };
        popupScaleSlider.Value = Math.Clamp(source.PopupScalePercent, 80, 150);
        syncingPopupScale = false;
        stagedPopupX = source.PopupCustomX;
        stagedPopupY = source.PopupCustomY;
        persistentTrafficSwitch.Checked = source.PersistentTrafficEnabled;
        appUsageSwitch.Checked = source.AppUsageTrackingEnabled;
        spikeAlertSwitch.Checked = source.BackgroundSpikeAlertEnabled;
        uptimeHistorySwitch.Checked = source.UptimeHistoryEnabled;
        globalHotkeySwitch.Checked = source.GlobalHotkeyEnabled;
        var hkIdx = hotkeyPicker.Items.IndexOf(source.GlobalHotkey);
        hotkeyPicker.SelectedIndex = hkIdx >= 0 ? hkIdx : 0;
        widgetEdgeSnapSwitch.Checked = source.MiniWidgetEdgeSnap;
        widgetHideFullscreenSwitch.Checked = source.MiniWidgetHideFullscreen;
        locationProfilesSwitch.Checked = source.LocationProfilesEnabled;
        schedulesEnabledSwitch.Checked = source.SchedulesEnabled;
        switchHooksSwitch.Checked = source.SwitchHooksEnabled;
        multiWanDownloaderSwitch.Checked = source.MultiWanDownloaderEnabled;
        downloadSuggestSwitch.Checked = source.DownloadSuggestionEnabled;
        txtDownloadFolder.Text = source.DownloadFolder;
        txtDownloadExcluded.Text = source.DownloadExcludedDomains;
        SetClamp(numDlStreams, source.DownloadStreamsPerAdapter);
        SetClamp(numDlConcurrent, source.MaxConcurrentDownloads);
        SetClamp(numDlSpeedLimit, (decimal)source.DownloadSpeedLimitMbPerSec);
        txtSwitchHook.Text = source.SwitchHookCommand;
        txtLocationProfiles.Text = string.Join("; ", (source.LocationProfiles ?? []).Select(p => $"{p.Name}={p.MatchSsidOrGateway}={p.PresetName}"));
        txtWatchlist.Text = string.Join("; ", (source.CustomWatchlist ?? []).Select(w => $"{w.Name}={w.Host}:{w.Port}"));

        SetClamp(numInterval, source.IntervalSeconds);
        SetClamp(numTimeout, source.TimeoutMs);
        SetClamp(numMinSamples, source.MinimumSamples);
        SetClamp(numOffline, source.OfflineCycles);
        SetClamp(numPoor, source.PoorCycles);
        SetClamp(numRecovery, source.RecoveryCycles);
        SetClamp(numCooldown, source.CooldownSeconds);
        SetClamp(numPoorLatency, source.PoorLatencyMs);
        SetClamp(numPoorLoss, source.PoorLossPercent);
        SetClamp(numMinMbps, (decimal)source.MinimumMbps);
        SetClamp(numScoreMargin, source.ScoreMargin);
        SetClamp(numSpeedInterval, source.SpeedIntervalSeconds);
        SetClamp(numSpeedKb, Math.Max(8, source.SpeedBytes / 1024));
        SetClamp(numUndoSeconds, source.SwitchUndoSeconds);
        SetClamp(numSpikeMb, (decimal)source.SpikeAlertMbPerSec);
        numSpeedInterval.Enabled = source.SpeedEnabled;
        numSpeedKb.Enabled = source.SpeedEnabled;

        txtSpeedUrl.Text = source.SpeedUrl;
        txtSpeedV4.Text = source.SpeedIPv4;
        txtSpeedV6.Text = source.SpeedIPv6;
        RefreshTargetsGrid();
    }

    private void RefreshTargetsGrid()
    {
        targetsGrid.Rows.Clear();
        foreach (var target in targetList)
            targetsGrid.Rows.Add(target.Url, target.IPv4, target.IPv6, target.DnsIPv4, target.DnsIPv6);
    }

    private void AddTarget()
    {
        if (targetList.Count >= 6)
        {
            MessageBox.Show(this, T("A maximum of 6 test destinations is supported."), T("Test Destinations"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var edited = EditTargetDialog(new ProbeTarget("https://", "", "", "", ""));
        if (edited is null) return;
        targetList.Add(edited);
        RefreshTargetsGrid();
        ValidateLive();
    }

    private void EditSelectedTarget()
    {
        if (targetsGrid.SelectedRows.Count == 0) return;
        var idx = targetsGrid.SelectedRows[0].Index;
        if (idx < 0 || idx >= targetList.Count) return;
        var edited = EditTargetDialog(targetList[idx]);
        if (edited is null) return;
        targetList[idx] = edited;
        RefreshTargetsGrid();
        ValidateLive();
    }

    private void RemoveSelectedTarget()
    {
        if (targetsGrid.SelectedRows.Count == 0) return;
        if (targetList.Count <= 2)
        {
            MessageBox.Show(this, T("At least 2 test destinations are required."), T("Test Destinations"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var idx = targetsGrid.SelectedRows[0].Index;
        if (idx < 0 || idx >= targetList.Count) return;
        targetList.RemoveAt(idx);
        RefreshTargetsGrid();
        ValidateLive();
    }

    private ProbeTarget? EditTargetDialog(ProbeTarget current)
    {
        using var dlg = new Form
        {
            Text = T("Edit Test Destination"), StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            Font = Font, BackColor = palette.Canvas, ForeColor = palette.TextPrimary
        };
        ThemePalette.FitToScreen(dlg, 460, 270, 420, 250);
        dlg.HandleCreated += (_, _) => ThemePalette.ApplyTitleBar(dlg, palette.Dark);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(14), ColumnCount = 2, RowCount = 6 };
        grid.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(dlg, 96)));
        grid.ColumnStyles.Add(new(SizeType.Percent, 100));

        TextBox Field(string label, string val, int row)
        {
            grid.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(dlg, 34)));
            grid.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = palette.TextSecondary }, 0, row);
            var tb = new TextBox { Dock = DockStyle.Fill, Text = val, BackColor = palette.SurfaceAlt, ForeColor = palette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Margin = new(0, 4, 0, 4) };
            grid.Controls.Add(tb, 1, row);
            return tb;
        }

        var url = Field("HTTPS URL:", current.Url, 0);
        var v4 = Field("Public IPv4:", current.IPv4, 1);
        var v6 = Field("Public IPv6:", current.IPv6, 2);
        var d4 = Field("DNS IPv4:", current.DnsIPv4, 3);
        var d6 = Field("DNS IPv6:", current.DnsIPv6, 4);

        grid.RowStyles.Add(new(SizeType.Percent, 100));
        var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 8, 0, 0) };
        var cancel = new RoundedButton { Text = T("Cancel"), DialogResult = DialogResult.Cancel };
        cancel.ApplyTheme(palette);
        cancel.Margin = new(8, 0, 0, 0);
        var ok = new RoundedButton { Text = T("Save"), DialogResult = DialogResult.OK, Variant = ButtonVariant.Primary };
        ok.ApplyTheme(palette);
        bar.Controls.AddRange([cancel, ok]);
        grid.Controls.Add(bar, 0, 5);
        grid.SetColumnSpan(bar, 2);
        dlg.Controls.Add(grid);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        return dlg.ShowDialog(this) == DialogResult.OK
            ? new ProbeTarget(url.Text.Trim(), v4.Text.Trim(), v6.Text.Trim(), d4.Text.Trim(), d6.Text.Trim())
            : null;
    }

    private Settings BuildCandidate() => choices.DeepCopy() with
    {
        Theme = themeBar.SelectedIndex switch { 1 => "Dark", 2 => "Light", _ => "Follow System" },
        Language = langBar.SelectedIndex == 1 ? "فارسی" : "English",
        TrayIconStyle = trayStyleBar.SelectedIndex == 1 ? "StatusColor" : "BrandBadge",
        ElevatedStartupTask = elevatedStartupSwitch.Checked,
        NotifyOnSwitch = notifySwitch.Checked,
        FlClashCompatibility = flClashSwitch.Checked,
        AutoCheckUpdatesEnabled = autoUpdateSwitch.Checked,
        AutoInstallUpdatesEnabled = autoInstallUpdateSwitch.Checked,
        SpeedEnabled = speedEnabledSwitch.Checked,
        GatewayCheckEnabled = gatewayCheckSwitch.Checked,
        CaptivePortalCheckEnabled = captivePortalSwitch.Checked,
        ProxyHealthCheckEnabled = proxyHealthSwitch.Checked,
        AutoDnsFailoverEnabled = autoDnsFailoverSwitch.Checked,
        SwitchUndoToastEnabled = undoToastSwitch.Checked,
        SwitchUndoSeconds = (int)numUndoSeconds.Value,
        SoundAlertsEnabled = soundAlertsSwitch.Checked,
        DisconnectSound = (soundPicker.SelectedItem as NamedChoice)?.Key ?? "SoftChime",
        DisconnectSoundPath = txtSoundPath.Text.Trim(),
        SoundVolumePercent = volumeSlider.Value,
        PopupPosition = (popupPositionPicker.SelectedItem as NamedChoice)?.Key ?? "BottomRight",
        PopupSize = popupSizeBar.SelectedIndex switch { 0 => "Compact", 2 => "Large", _ => "Medium" },
        PopupScalePercent = popupScaleSlider.Value,
        PopupCustomX = stagedPopupX,
        PopupCustomY = stagedPopupY,
        PersistentTrafficEnabled = persistentTrafficSwitch.Checked,
        AppUsageTrackingEnabled = appUsageSwitch.Checked,
        BackgroundSpikeAlertEnabled = spikeAlertSwitch.Checked,
        SpikeAlertMbPerSec = (double)numSpikeMb.Value,
        UptimeHistoryEnabled = uptimeHistorySwitch.Checked,
        GlobalHotkeyEnabled = globalHotkeySwitch.Checked,
        GlobalHotkey = hotkeyPicker.SelectedItem?.ToString() ?? "Ctrl+Alt+N",
        MiniWidgetEdgeSnap = widgetEdgeSnapSwitch.Checked,
        MiniWidgetHideFullscreen = widgetHideFullscreenSwitch.Checked,
        LocationProfilesEnabled = locationProfilesSwitch.Checked,
        SchedulesEnabled = schedulesEnabledSwitch.Checked,
        LocationProfiles = ParseLocationProfiles(txtLocationProfiles.Text),
        SwitchHooksEnabled = switchHooksSwitch.Checked,
        SwitchHookCommand = txtSwitchHook.Text.Trim(),
        MultiWanDownloaderEnabled = multiWanDownloaderSwitch.Checked,
        DownloadSuggestionEnabled = downloadSuggestSwitch.Checked,
        DownloadFolder = txtDownloadFolder.Text.Trim(),
        DownloadStreamsPerAdapter = (int)numDlStreams.Value,
        MaxConcurrentDownloads = (int)numDlConcurrent.Value,
        DownloadSpeedLimitMbPerSec = (double)numDlSpeedLimit.Value,
        DownloadExcludedDomains = txtDownloadExcluded.Text.Trim(),
        CustomWatchlist = ParseWatchlist(txtWatchlist.Text),
        IntervalSeconds = (int)numInterval.Value,
        TimeoutMs = (int)numTimeout.Value,
        MinimumSamples = (int)numMinSamples.Value,
        OfflineCycles = (int)numOffline.Value,
        PoorCycles = (int)numPoor.Value,
        RecoveryCycles = (int)numRecovery.Value,
        CooldownSeconds = (int)numCooldown.Value,
        PoorLatencyMs = (int)numPoorLatency.Value,
        PoorLossPercent = (int)numPoorLoss.Value,
        MinimumMbps = (double)numMinMbps.Value,
        ScoreMargin = (int)numScoreMargin.Value,
        SpeedIntervalSeconds = (int)numSpeedInterval.Value,
        SpeedBytes = (int)numSpeedKb.Value * 1024,
        Targets = targetList.Select(t => t with { }).ToList(),
        SpeedUrl = txtSpeedUrl.Text.Trim(),
        SpeedIPv4 = txtSpeedV4.Text.Trim(),
        SpeedIPv6 = txtSpeedV6.Text.Trim()
    };

    private static List<LocationProfile> ParseLocationProfiles(string text)
    {
        var list = new List<LocationProfile>();
        foreach (var entry in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split('=', StringSplitOptions.TrimEntries);
            if (parts.Length >= 3 && parts[0].Length > 0 && parts[1].Length > 0)
                list.Add(new LocationProfile(parts[0], parts[1], parts[2]));
        }
        return list;
    }

    private static List<WatchTarget> ParseWatchlist(string text)
    {
        var list = new List<WatchTarget>();
        foreach (var entry in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = entry.IndexOf('=');
            var name = eq > 0 ? entry[..eq].Trim() : entry;
            var target = eq > 0 ? entry[(eq + 1)..].Trim() : entry;
            var colon = target.LastIndexOf(':');
            var host = target;
            var port = 443;
            if (colon > 0 && int.TryParse(target[(colon + 1)..], out var p) && p is >= 1 and <= 65535)
            {
                host = target[..colon].Trim();
                port = p;
            }
            if (!string.IsNullOrWhiteSpace(host)) list.Add(new WatchTarget(name, host, port));
        }
        return list;
    }

    private void ValidateLive()
    {
        try
        {
            Preferences.Validate(BuildCandidate());
            validationLabel.ForeColor = palette.Success;
            validationLabel.Text = T("✓ All settings and test destinations are valid.");
        }
        catch (Exception error)
        {
            validationLabel.ForeColor = palette.Danger;
            validationLabel.Text = $"⚠ {error.Message}";
        }
    }

    private void ExportConfig()
    {
        try
        {
            var portable = Preferences.ExportPortable(BuildCandidate());
            using var dlg = new SaveFileDialog
            {
                Title = T("Export Portable NetSwitch Settings"),
                Filter = "JSON files (*.json)|*.json",
                FileName = "netswitch-config.json"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            JsonFile.Write(dlg.FileName, portable);
            presetStatusLabel.Text = $"Exported portable config to {Path.GetFileName(dlg.FileName)}.";
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "Export Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ImportConfig()
    {
        try
        {
            using var dlg = new OpenFileDialog
            {
                Title = T("Import NetSwitch Settings"),
                Filter = "JSON files (*.json)|*.json"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            var loaded = JsonFile.Read<Settings>(dlg.FileName)
                ?? throw new InvalidDataException("Selected settings file is empty.");
            choices = Preferences.MergeImported(choices, loaded);
            targetList.Clear();
            targetList.AddRange(choices.Targets.Select(t => t with { }));
            LoadValuesFrom(choices);
            presetStatusLabel.Text = $"Imported portable config from {Path.GetFileName(dlg.FileName)}. Click Save Settings to apply.";
            ValidateLive();
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "Import Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    internal void Save()
    {
        try
        {
            Value = Preferences.Validate(BuildCandidate());
            DialogResult = DialogResult.OK;
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static FluentStepper Stepper(decimal min, decimal max, decimal increment, int decimals = 0, string unit = "") => new()
    {
        Minimum = min, Maximum = max, Increment = increment, DecimalPlaces = decimals, UnitSuffix = unit
    };

    private static void SetClamp(FluentStepper control, decimal value) =>
        control.Value = Math.Clamp(value, control.Minimum, control.Maximum);

    private void StyleComboBox(ComboBox box)
    {
        box.BackColor = palette.SurfaceAlt;
        box.ForeColor = palette.TextPrimary;
        box.DrawMode = DrawMode.OwnerDrawFixed;
        box.ItemHeight = ThemePalette.Scale(this, 22);
        box.DrawItem += (_, args) =>
        {
            if (args.Index < 0) return;
            var sel = (args.State & DrawItemState.Selected) != 0 && (args.State & DrawItemState.ComboBoxEdit) == 0;
            using var bg = new SolidBrush(sel ? palette.AccentSoft : palette.SurfaceAlt);
            args.Graphics.FillRectangle(bg, args.Bounds);
            TextRenderer.DrawText(args.Graphics, box.Items[args.Index]?.ToString() ?? "", box.Font,
                new Rectangle(args.Bounds.X + 6, args.Bounds.Y, args.Bounds.Width - 10, args.Bounds.Height),
                palette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
    }

    private static void SelectChoiceByKey(ComboBox box, string key)
    {
        for (var i = 0; i < box.Items.Count; i++)
        {
            if (box.Items[i] is NamedChoice c && string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedIndex = i;
                return;
            }
        }
        if (box.Items.Count > 0) box.SelectedIndex = 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            previewToast?.Dispose();
            dialogIcon?.Dispose();
            titleFont.Dispose();
            sectionFont.Dispose();
            rowTitleFont.Dispose();
            descFont.Dispose();
            gridHeaderFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed record NamedChoice(string Key, string Label) { public override string ToString() => Label; }
}
