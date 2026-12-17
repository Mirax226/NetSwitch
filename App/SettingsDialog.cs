using NetSwitch.Core;

namespace NetSwitch;

internal sealed class SettingsDialog : Form
{
    private readonly ThemePalette palette;
    private Settings choices;
    private readonly List<ProbeTarget> targetList;

    private readonly ToggleSwitch startupSwitch = new() { Text = "Start NetSwitch with Windows" };
    private readonly ToggleSwitch notifySwitch = new() { Text = "Show desktop notification on automatic switch" };
    private readonly ToggleSwitch flClashSwitch = new() { Text = "FlClash / Proxy TUN compatibility (manage InterfaceMetric)" };
    private readonly ToggleSwitch speedEnabledSwitch = new() { Text = "Enable periodic download speed tests" };
    private readonly SegmentedBar themeBar = new("Follow System", "Dark", "Light");

    private readonly NumericUpDown numInterval = Stepper(2, 300, 1);
    private readonly NumericUpDown numTimeout = Stepper(200, 10000, 100);
    private readonly NumericUpDown numMinSamples = Stepper(1, 30, 1);
    private readonly NumericUpDown numOffline = Stepper(1, 30, 1);
    private readonly NumericUpDown numPoor = Stepper(1, 30, 1);
    private readonly NumericUpDown numRecovery = Stepper(1, 30, 1);
    private readonly NumericUpDown numCooldown = Stepper(0, 3600, 5);
    private readonly NumericUpDown numPoorLatency = Stepper(20, 4000, 25);
    private readonly NumericUpDown numPoorLoss = Stepper(1, 100, 5);
    private readonly NumericUpDown numMinMbps = Stepper(0, 1000, 0.1m, 1);
    private readonly NumericUpDown numScoreMargin = Stepper(1, 100, 1);
    private readonly NumericUpDown numSpeedInterval = Stepper(30, 3600, 15);
    private readonly NumericUpDown numSpeedKb = Stepper(8, 1024, 32);

    private readonly SmoothGrid targetsGrid = new() { Dock = DockStyle.Fill };
    private readonly TextBox txtSpeedUrl = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox txtSpeedV4 = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox txtSpeedV6 = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly Label validationLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label presetStatusLabel = new() { AutoSize = true };

    private readonly Font titleFont = new("Segoe UI Bold", 14.5f, FontStyle.Bold);
    private readonly Font sectionFont = new("Segoe UI Semibold", 9.5f);
    private readonly Font descFont = new("Segoe UI", 8.25f);
    private readonly Font gridHeaderFont = new("Segoe UI Semibold", 8.75f);
    private readonly Icon? dialogIcon;

    internal Settings? Value { get; private set; }
    internal bool StartWithWindows => startupSwitch.Checked;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int IntervalSecondsValue
    {
        get => (int)numInterval.Value;
        set => numInterval.Value = Math.Clamp(value, numInterval.Minimum, numInterval.Maximum);
    }

    internal SettingsDialog(Settings settings, bool startWithWindows, bool dark)
    {
        choices = settings.DeepCopy();
        targetList = choices.Targets.Select(t => t with { }).ToList();
        palette = ThemePalette.For(dark);

        Text = "NetSwitch Settings";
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

        Build();
        LoadValuesFrom(choices);
        ValidateLive();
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
        header.Controls.Add(new Label { Text = "Settings", AutoSize = true, Font = titleFont, ForeColor = palette.TextPrimary, Margin = new(0) });
        header.Controls.Add(new Label { Text = "Tune failover behavior, appearance, and connectivity test destinations.", AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 1, 0, 0) });
        root.Controls.Add(header);

        // Fluent TabControl (3 tabs)
        var tabs = new FluentTabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildGeneralTab());
        tabs.TabPages.Add(BuildMonitoringTab());
        tabs.TabPages.Add(BuildDestinationsTab());
        tabs.ApplyTheme(palette);
        root.Controls.Add(tabs);

        // Footer
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new(0, 6, 0, 0) };
        footer.ColumnStyles.Add(new(SizeType.Percent, 50));
        footer.ColumnStyles.Add(new(SizeType.Percent, 50));

        var leftBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new(0) };
        var resetAll = new RoundedButton { Text = "Reset Defaults" };
        resetAll.ApplyTheme(palette);
        resetAll.Margin = new(0, 0, 6, 0);
        resetAll.Click += (_, _) =>
        {
            choices = new Settings { Mode = choices.Mode, Priority = [.. choices.Priority], Adapters = new(choices.Adapters) };
            targetList.Clear();
            targetList.AddRange(choices.Targets.Select(t => t with { }));
            LoadValuesFrom(choices);
            presetStatusLabel.Text = "Restored factory defaults.";
            ValidateLive();
        };
        var importBtn = new RoundedButton { Text = "Import…" };
        importBtn.ApplyTheme(palette);
        importBtn.Margin = new(0, 0, 6, 0);
        importBtn.Click += (_, _) => ImportConfig();
        var exportBtn = new RoundedButton { Text = "Export…" };
        exportBtn.ApplyTheme(palette);
        exportBtn.Click += (_, _) => ExportConfig();
        leftBtns.Controls.AddRange([resetAll, importBtn, exportBtn]);
        footer.Controls.Add(leftBtns, 0, 0);

        var rightBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new(0) };
        var cancel = new RoundedButton { Text = "Cancel", DialogResult = DialogResult.Cancel };
        cancel.ApplyTheme(palette);
        cancel.Margin = new(8, 0, 0, 0);
        var save = new RoundedButton { Text = "Save Settings", Variant = ButtonVariant.Primary };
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
        var page = new TabPage("General & Presets") { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(2, 10, 2, 4), AutoScroll = true };
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2 };
        stack.ColumnStyles.Add(new(SizeType.Percent, 100));

        // Quick Presets Card
        var presetCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 12), Margin = new(0, 0, 0, 12) };
        presetCard.ApplyTheme(palette);
        var presetLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 3, BackColor = palette.Surface };
        presetLayout.Controls.Add(new Label { Text = "QUICK TUNING PROFILES", AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 4) });
        presetLayout.Controls.Add(new Label { Text = "Choose a one-click profile tailored to your connection stability, or customize values in the next tab.", AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 0, 0, 10) });

        var presetGrid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, BackColor = palette.Surface, Margin = new(0) };
        presetGrid.ColumnStyles.Add(new(SizeType.Percent, 50));
        presetGrid.ColumnStyles.Add(new(SizeType.Percent, 50));
        presetGrid.Controls.Add(PresetTile("Balanced (Recommended)", "5s checks • 3.5s timeout • 30s cooldown", () => ApplyPreset("Balanced")), 0, 0);
        presetGrid.Controls.Add(PresetTile("Fast Failover", "3s checks • 2.4s timeout • quick switch", () => ApplyPreset("FastFailover")), 1, 0);
        presetGrid.Controls.Add(PresetTile("Ultra-Stable (Anti-Flap)", "6s checks • 4.5s timeout • 60s cooldown", () => ApplyPreset("UltraStable")), 0, 1);
        presetGrid.Controls.Add(PresetTile("Low Data / Metered", "10s checks • speed tests disabled", () => ApplyPreset("LowData")), 1, 1);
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
        var sysLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 6, BackColor = palette.Surface };
        sysLayout.Controls.Add(new Label { Text = "SYSTEM & APPEARANCE", UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 10) });

        var themeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = palette.Surface, Margin = new(0, 0, 0, 12) };
        themeRow.Controls.Add(new Label { Text = "Theme:", AutoSize = true, Margin = new(0, 6, 12, 0), ForeColor = palette.TextPrimary, Font = sectionFont });
        themeBar.ApplyTheme(palette);
        themeRow.Controls.Add(themeBar);
        sysLayout.Controls.Add(themeRow);

        foreach (var toggle in new[] { startupSwitch, notifySwitch, flClashSwitch })
        {
            toggle.ApplyTheme(palette);
            toggle.Dock = DockStyle.Top;
            toggle.Margin = new(0, 2, 0, 6);
            sysLayout.Controls.Add(toggle);
        }
        sysLayout.Controls.Add(new Label
        {
            Text = "Tip: Keep FlClash / Proxy TUN compatibility enabled when using Mihomo, FlClash, or split-route TUN proxies.",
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
        presetStatusLabel.Text = $"Applied '{name}' profile. Click Save Settings to keep changes.";
        ValidateLive();
    }

    private TabPage BuildMonitoringTab()
    {
        var page = new TabPage("Monitoring & Failover") { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(2, 10, 2, 4), AutoScroll = true };
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 3 };
        stack.ColumnStyles.Add(new(SizeType.Percent, 100));

        stack.Controls.Add(BuildSectionCard("PROBING & TIMING",
            ("Check Interval (seconds)", "How often NetSwitch probes each physical adapter.", numInterval),
            ("Probe Timeout (ms)", "Max wait per HTTPS probe (must be less than Check Interval).", numTimeout),
            ("Minimum Valid Samples", "Samples required before automatic switching evaluates a link.", numMinSamples)));

        stack.Controls.Add(BuildSectionCard("FAILOVER SENSITIVITY",
            ("Offline Cycles", "Consecutive failed cycles before emergency failover.", numOffline),
            ("Poor Quality Cycles", "Consecutive degraded cycles before leaving a poor link.", numPoor),
            ("Recovery Cycles", "Consecutive healthy cycles required to trust a standby link.", numRecovery),
            ("Switch Cooldown (seconds)", "Wait time between non-emergency switches to prevent flapping.", numCooldown)));

        var speedCard = BuildSectionCard("QUALITY & SPEED THRESHOLDS",
            ("Poor Latency (ms)", "Average latency at or above which a connection is degraded.", numPoorLatency),
            ("Poor Probe Loss (%)", "Probe failure percentage that marks a cycle degraded.", numPoorLoss),
            ("Minimum Speed (Mb/s)", "Download speed below which a connection is marked poor.", numMinMbps),
            ("Smart Auto Score Margin", "Score advantage required to switch electively in Smart Auto.", numScoreMargin),
            ("Speed Test Interval (sec)", "How often staggered speed tests run per adapter.", numSpeedInterval),
            ("Speed Payload Size (KB)", "Lightweight download sample size (8–1024 KB).", numSpeedKb));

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

    private CardPanel BuildSectionCard(string title, params (string Label, string Description, NumericUpDown Input)[] rows)
    {
        var card = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 12, 14, 10), Margin = new(0, 0, 0, 10) };
        card.ApplyTheme(palette);
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = rows.Length + 2, BackColor = palette.Surface };
        table.ColumnStyles.Add(new(SizeType.Percent, 100));
        table.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 110)));

        var heading = new Label { Text = title, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 8) };
        table.Controls.Add(heading, 0, 0);
        table.SetColumnSpan(heading, 2);

        for (var i = 0; i < rows.Length; i++)
        {
            var (label, desc, input) = rows[i];
            var textStack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, BackColor = palette.Surface, Margin = new(0, 2, 10, 6) };
            textStack.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = palette.TextPrimary, Font = new("Segoe UI Semibold", 9f), Margin = new(0) });
            textStack.Controls.Add(new Label { Text = desc, AutoSize = true, ForeColor = palette.TextSecondary, Font = descFont, Margin = new(0) });
            input.BackColor = palette.SurfaceAlt;
            input.ForeColor = palette.TextPrimary;
            input.Dock = DockStyle.Fill;
            input.Margin = new(0, 6, 0, 6);
            input.ValueChanged += (_, _) => ValidateLive();
            table.Controls.Add(textStack, 0, i + 1);
            table.Controls.Add(input, 1, i + 1);
        }

        card.Controls.Add(table);
        return card;
    }

    private TabPage BuildDestinationsTab()
    {
        var page = new TabPage("Test Destinations") { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(2, 10, 2, 4) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 40)));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 106)));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 26)));

        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Url", HeaderText = "HTTPS URL", FillWeight = 36, SortMode = DataGridViewColumnSortMode.NotSortable });
        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "IPv4", HeaderText = "IPv4", FillWeight = 18, SortMode = DataGridViewColumnSortMode.NotSortable });
        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "IPv6", HeaderText = "IPv6", FillWeight = 22, SortMode = DataGridViewColumnSortMode.NotSortable });
        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Dns4", HeaderText = "DNS v4", FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Dns6", HeaderText = "DNS v6", FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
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
        var addBtn = new RoundedButton { Text = "+ Add Target" };
        var editBtn = new RoundedButton { Text = "Edit Selected" };
        var removeBtn = new RoundedButton { Text = "Remove", Variant = ButtonVariant.Danger };
        var resetBtn = new RoundedButton { Text = "Reset Destinations" };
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
        speedGrid.Controls.Add(new Label { Text = "Speed URL:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = palette.TextSecondary }, 0, 0);
        speedGrid.Controls.Add(txtSpeedUrl, 1, 0);
        speedGrid.SetColumnSpan(txtSpeedUrl, 3);
        speedGrid.Controls.Add(new Label { Text = "Speed IPv4:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = palette.TextSecondary }, 0, 1);
        speedGrid.Controls.Add(txtSpeedV4, 1, 1);
        speedGrid.Controls.Add(new Label { Text = "Speed IPv6:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = palette.TextSecondary, Padding = new(0, 0, 6, 0) }, 2, 1);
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
        flClashSwitch.Checked = source.FlClashCompatibility;
        speedEnabledSwitch.Checked = source.SpeedEnabled;
        themeBar.SelectedIndex = source.Theme switch { "Dark" => 1, "Light" => 2, _ => 0 };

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
            MessageBox.Show(this, "A maximum of 6 test destinations is supported.", "Test Destinations", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            MessageBox.Show(this, "At least 2 test destinations are required.", "Test Destinations", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
            Text = "Edit Probe Target", StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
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
        var cancel = new RoundedButton { Text = "Cancel", DialogResult = DialogResult.Cancel };
        cancel.ApplyTheme(palette);
        cancel.Margin = new(8, 0, 0, 0);
        var ok = new RoundedButton { Text = "Apply", DialogResult = DialogResult.OK, Variant = ButtonVariant.Primary };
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
        NotifyOnSwitch = notifySwitch.Checked,
        FlClashCompatibility = flClashSwitch.Checked,
        SpeedEnabled = speedEnabledSwitch.Checked,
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

    private void ValidateLive()
    {
        try
        {
            Preferences.Validate(BuildCandidate());
            validationLabel.ForeColor = palette.Success;
            validationLabel.Text = "✓ All settings and test destinations are valid.";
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
                Title = "Export Portable NetSwitch Settings",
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
                Title = "Import NetSwitch Settings",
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

    private static NumericUpDown Stepper(decimal min, decimal max, decimal increment, int decimals = 0) => new()
    {
        Minimum = min, Maximum = max, Increment = increment, DecimalPlaces = decimals,
        BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Right
    };

    private static void SetClamp(NumericUpDown control, decimal value) =>
        control.Value = Math.Clamp(value, control.Minimum, control.Maximum);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            dialogIcon?.Dispose();
            titleFont.Dispose();
            sectionFont.Dispose();
            descFont.Dispose();
            gridHeaderFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
