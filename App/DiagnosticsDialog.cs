using System.Text;
using System.Text.Json;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class DiagnosticsDialog : Form
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly ThemePalette palette;
    private Settings settings;
    private readonly Func<Task<MonitorSnapshot>> refreshSnapshot;
    private readonly Func<IReadOnlyList<DefaultRoute>> readRoutes;
    private readonly Func<bool> isRecoveryPending;
    private readonly Action<Settings>? onApplyTuning;
    private readonly IReadOnlyList<SwitchEvent> recentEvents;
    private readonly Func<Adapter, string> displayName;

    private readonly StatusPill criticalPill = new();
    private readonly StatusPill warningPill = new();
    private readonly StatusPill infoPill = new();
    private readonly RoundedButton applyFixButton = new() { Text = Strings.T("Apply Recommended Fixes"), Variant = ButtonVariant.Primary, Visible = false };

    private readonly SmoothGrid findingsGrid = new() { Dock = DockStyle.Fill };
    private readonly ComboBox adapterPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly Label adapterSummary = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly SmoothGrid probesGrid = new() { Dock = DockStyle.Fill };
    private readonly SmoothGrid routesGrid = new() { Dock = DockStyle.Fill };
    private readonly RoundedButton runCheckButton = new() { Text = Strings.T("Run Fresh Check"), Variant = ButtonVariant.Primary };
    private readonly RoundedButton publicIpButton = new() { Text = Strings.T("Check Public IP") };
    private readonly Label footerStatus = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };

    private MonitorSnapshot? currentSnapshot;
    private IReadOnlyList<DefaultRoute> currentRoutes = [];
    private IReadOnlyList<DiagnosticFinding> currentFindings = [];
    private Settings? suggestedSettings;
    private string suggestedSummary = "";
    private string? preferredAdapterId;
    private readonly Font boldCellFont = new("Segoe UI Semibold", 9f);
    private readonly Font sectionLabelFont = new("Segoe UI Semibold", 8.25f);
    private readonly Font adapterSummaryFont = new("Segoe UI", 8.5f);
    private readonly Font badgeFont = new("Segoe UI Semibold", 8.25f);
    private readonly Icon? dialogIcon;

    internal DiagnosticsDialog(
        Settings settings,
        MonitorSnapshot? initialSnapshot,
        string? selectedAdapterId,
        IReadOnlyList<SwitchEvent> events,
        Func<Adapter, string> displayName,
        Func<Task<MonitorSnapshot>> refreshSnapshot,
        Func<IReadOnlyList<DefaultRoute>> readRoutes,
        Func<bool> isRecoveryPending,
        bool dark,
        Action<Settings>? onApplyTuning = null)
    {
        this.settings = settings;
        this.currentSnapshot = initialSnapshot;
        this.preferredAdapterId = selectedAdapterId ?? initialSnapshot?.Active;
        this.recentEvents = events;
        this.displayName = displayName;
        this.refreshSnapshot = refreshSnapshot;
        this.readRoutes = readRoutes;
        this.isRecoveryPending = isRecoveryPending;
        this.onApplyTuning = onApplyTuning;
        palette = ThemePalette.For(dark);
        dialogIcon = BrandIcons.LoadAppIcon();
        if (dialogIcon is not null) Icon = dialogIcon;

        Text = Strings.T("NetSwitch Diagnostics & Health Inspector");
        Font = new("Segoe UI", 9.25f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        DoubleBuffered = true;

        ThemePalette.FitToScreen(this, 960, 680, 740, 520);

        Build();
        ApplyTheme();
        LoadRoutesSafe();
        PopulateAll();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 42)));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 46)));
        Controls.Add(root);

        // Top summary strip
        var topBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0, 0, 0, 8) };
        topBar.ColumnStyles.Add(new(SizeType.Percent, 100));
        topBar.ColumnStyles.Add(new(SizeType.AutoSize));

        var pills = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new(0, 4, 0, 0), Margin = new(0) };
        criticalPill.Margin = new(0, 0, 8, 0);
        warningPill.Margin = new(0, 0, 8, 0);
        infoPill.Margin = new(0, 0, 8, 0);
        pills.Controls.AddRange([criticalPill, warningPill, infoPill]);
        topBar.Controls.Add(pills, 0, 0);

        applyFixButton.ApplyTheme(palette);
        applyFixButton.Click += (_, _) => ApplyRecommendedFixes();
        topBar.Controls.Add(applyFixButton, 1, 0);
        root.Controls.Add(topBar);

        // Fluent TabControl (zero white Win32 borders)
        var tabs = new FluentTabControl { Dock = DockStyle.Fill };
        var healthTab = new TabPage(Strings.T("Health & Live Probes")) { Padding = new(2, 10, 2, 2), BackColor = palette.Canvas, ForeColor = palette.TextPrimary };
        var routesTab = new TabPage(Strings.T("Windows Routing Table")) { Padding = new(2, 10, 2, 2), BackColor = palette.Canvas, ForeColor = palette.TextPrimary };

        var healthLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        healthLayout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 24)));
        healthLayout.RowStyles.Add(new(SizeType.Percent, 44));
        healthLayout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 96)));
        healthLayout.RowStyles.Add(new(SizeType.Percent, 56));

        healthLayout.Controls.Add(new Label
        {
            Text = Strings.T("AUTOMATED DIAGNOSTICS & RECOMMENDATIONS"),
            UseMnemonic = false,
            Dock = DockStyle.Fill, Font = sectionLabelFont,
            ForeColor = palette.TextSecondary, TextAlign = ContentAlignment.BottomLeft
        });

        findingsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Severity", HeaderText = Strings.T("Severity"), FillWeight = 15, SortMode = DataGridViewColumnSortMode.NotSortable });
        findingsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Finding", HeaderText = Strings.T("Finding"), FillWeight = 30, SortMode = DataGridViewColumnSortMode.NotSortable });
        findingsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Detail", HeaderText = Strings.T("Detail & Recommendation"), FillWeight = 55, SortMode = DataGridViewColumnSortMode.NotSortable });
        findingsGrid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        findingsGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        findingsGrid.CellPainting += PaintFindingsCell;
        var findingsCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(8), Margin = new(0, 4, 0, 10) };
        findingsCard.ApplyTheme(palette);
        findingsCard.Controls.Add(findingsGrid);
        healthLayout.Controls.Add(findingsCard);

        var adapterCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(12, 8, 12, 8), Margin = new(0, 0, 0, 10) };
        adapterCard.ApplyTheme(palette);
        var adapterLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = palette.Surface };
        adapterLayout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 32)));
        adapterLayout.RowStyles.Add(new(SizeType.Percent, 100));
        var pickerRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new(0), Padding = new(0), BackColor = palette.Surface };
        pickerRow.Controls.Add(new Label { Text = Strings.T("Inspect Connection:"), AutoSize = true, Margin = new(0, 5, 8, 0), Font = boldCellFont, ForeColor = palette.TextPrimary });
        adapterPicker.DrawMode = DrawMode.OwnerDrawFixed;
        adapterPicker.ItemHeight = ThemePalette.Scale(this, 22);
        adapterPicker.DrawItem += (_, args) =>
        {
            if (args.Index < 0) return;
            var sel = (args.State & DrawItemState.Selected) != 0 && (args.State & DrawItemState.ComboBoxEdit) == 0;
            using var bg = new SolidBrush(sel ? palette.AccentSoft : palette.SurfaceAlt);
            args.Graphics.FillRectangle(bg, args.Bounds);
            TextRenderer.DrawText(args.Graphics, adapterPicker.Items[args.Index]?.ToString() ?? "", adapterPicker.Font,
                new Rectangle(args.Bounds.X + 6, args.Bounds.Y, args.Bounds.Width - 10, args.Bounds.Height),
                palette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        adapterPicker.SelectedIndexChanged += (_, _) => PopulateSelectedAdapter();
        pickerRow.Controls.Add(adapterPicker);
        adapterLayout.Controls.Add(pickerRow);
        adapterSummary.Font = adapterSummaryFont;
        adapterLayout.Controls.Add(adapterSummary);
        adapterCard.Controls.Add(adapterLayout);
        healthLayout.Controls.Add(adapterCard);

        probesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Target", HeaderText = Strings.T("HTTPS Target"), FillWeight = 28, SortMode = DataGridViewColumnSortMode.NotSortable });
        probesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "IP", HeaderText = Strings.T("IP Address"), FillWeight = 16, SortMode = DataGridViewColumnSortMode.NotSortable });
        probesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Family", HeaderText = Strings.T("Family"), FillWeight = 9, SortMode = DataGridViewColumnSortMode.NotSortable });
        probesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Tcp", HeaderText = "TCP", FillWeight = 9, SortMode = DataGridViewColumnSortMode.NotSortable });
        probesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Https", HeaderText = "HTTPS", FillWeight = 10, SortMode = DataGridViewColumnSortMode.NotSortable });
        probesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rtt", HeaderText = "RTT", FillWeight = 10, SortMode = DataGridViewColumnSortMode.NotSortable });
        probesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Detail", HeaderText = Strings.T("Detail"), FillWeight = 28, SortMode = DataGridViewColumnSortMode.NotSortable });
        probesGrid.RowTemplate.Height = ThemePalette.Scale(this, 34);
        probesGrid.CellPainting += PaintProbeCell;
        var probesCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(8), Margin = new(0) };
        probesCard.ApplyTheme(palette);
        probesCard.Controls.Add(probesGrid);
        healthLayout.Controls.Add(probesCard);

        healthTab.Controls.Add(healthLayout);
        tabs.TabPages.Add(healthTab);

        routesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Adapter", HeaderText = Strings.T("Adapter"), FillWeight = 24, SortMode = DataGridViewColumnSortMode.NotSortable });
        routesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Family", HeaderText = Strings.T("Family"), FillWeight = 10, SortMode = DataGridViewColumnSortMode.NotSortable });
        routesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Gateway", HeaderText = Strings.T("Gateway"), FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        routesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "IfMetric", HeaderText = Strings.T("Interface Metric"), FillWeight = 13, SortMode = DataGridViewColumnSortMode.NotSortable });
        routesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Auto", HeaderText = Strings.T("Auto Metric"), FillWeight = 11, SortMode = DataGridViewColumnSortMode.NotSortable });
        routesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RouteMetric", HeaderText = Strings.T("Route Metric"), FillWeight = 11, SortMode = DataGridViewColumnSortMode.NotSortable });
        routesGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Effective", HeaderText = Strings.T("Effective"), FillWeight = 11, SortMode = DataGridViewColumnSortMode.NotSortable });
        routesGrid.RowTemplate.Height = ThemePalette.Scale(this, 34);
        var routesCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(8) };
        routesCard.ApplyTheme(palette);
        routesCard.Controls.Add(routesGrid);
        routesTab.Controls.Add(routesCard);
        tabs.TabPages.Add(routesTab);
        tabs.ApplyTheme(palette);
        root.Controls.Add(tabs);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new(0, 8, 0, 0) };
        footer.ColumnStyles.Add(new(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new(SizeType.AutoSize));
        footerStatus.ForeColor = palette.TextSecondary;
        footer.Controls.Add(footerStatus);

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Margin = new(0) };
        runCheckButton.Click += async (_, _) => await RunFreshCheck();
        publicIpButton.Click += async (_, _) => await CheckPublicIps();
        var copyButton = new RoundedButton { Text = Strings.T("Copy Report") };
        copyButton.Click += (_, _) => CopyReport();
        var exportButton = new RoundedButton { Text = Strings.T("Export JSON…") };
        exportButton.Click += (_, _) => ExportJson();
        var closeButton = new RoundedButton { Text = Strings.T("Close"), DialogResult = DialogResult.OK };
        foreach (var btn in new[] { runCheckButton, publicIpButton, copyButton, exportButton, closeButton })
        {
            btn.ApplyTheme(palette);
            btn.Margin = new(6, 0, 0, 0);
            buttons.Controls.Add(btn);
        }
        footer.Controls.Add(buttons);
        root.Controls.Add(footer);
        AcceptButton = closeButton;
        CancelButton = closeButton;
    }

    private void ApplyTheme()
    {
        StyleGrid(findingsGrid);
        StyleGrid(probesGrid);
        StyleGrid(routesGrid);
        adapterPicker.BackColor = palette.SurfaceAlt;
        adapterPicker.ForeColor = palette.TextPrimary;
        adapterSummary.ForeColor = palette.TextSecondary;
    }

    private void StyleGrid(SmoothGrid grid)
    {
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
        grid.ColumnHeadersDefaultCellStyle.Font = boldCellFont;
        grid.ColumnHeadersDefaultCellStyle.Padding = new(6, 0, 6, 0);
        grid.DefaultCellStyle.Padding = new(6, 4, 6, 4);
    }

    private void LoadRoutesSafe()
    {
        try { currentRoutes = readRoutes(); }
        catch { currentRoutes = []; }
    }

    private void PopulateAll()
    {
        if (currentSnapshot is null)
        {
            criticalPill.SetState(Strings.F("{0} Critical", 0), palette.TextSecondary, palette.SurfaceAlt);
            warningPill.SetState(Strings.F("{0} Warnings", 0), palette.TextSecondary, palette.SurfaceAlt);
            infoPill.SetState(Strings.T("Ready"), palette.Accent, palette.AccentSoft);
            applyFixButton.Visible = false;
            findingsGrid.EmptyMessage = Strings.T("No snapshot yet — click Run Fresh Check to analyze your connections.");
            footerStatus.Text = Strings.T("No snapshot yet. Click Run Fresh Check to inspect live connections.");
            return;
        }

        var diagInput = new DiagnosticsInput(
            settings,
            currentSnapshot.Networks.Select(item => new AdapterDiagnosticInput(
                item.Adapter.Id,
                displayName(item.Adapter),
                item.Adapter.Name,
                item.Adapter.Kind,
                item.Adapter.Up,
                item.Adapter.Eligible,
                settings.Adapters.GetValueOrDefault(item.Adapter.Id)?.Excluded ?? false,
                WindowsNetwork.HasGlobalIPv6(item.Adapter),
                item.Adapter.Routes.Any(route => route.Key.Family == 23),
                item.Adapter.Routes.Where(route => route.Key.Family == 2).Select(route => route.Key.Gateway).ToArray(),
                item.Quality,
                item.Probes)).ToArray(),
            currentSnapshot.Active,
            currentSnapshot.Overlay,
            currentSnapshot.OverlayManaged,
            currentSnapshot.RouteStatus,
            isRecoveryPending(),
            recentEvents.Select(e => new SwitchRecord(e.At, e.Connection, e.Outcome)).ToArray(),
            DateTimeOffset.UtcNow);

        currentFindings = DiagnosticsAnalyzer.Analyze(diagInput);
        suggestedSettings = DiagnosticsAnalyzer.SuggestTuning(diagInput, out suggestedSummary);
        applyFixButton.Visible = suggestedSettings is not null && onApplyTuning is not null;

        var critCount = currentFindings.Count(f => f.Severity == DiagnosticSeverity.Critical);
        var warnCount = currentFindings.Count(f => f.Severity == DiagnosticSeverity.Warning);
        var infoCount = currentFindings.Count(f => f.Severity == DiagnosticSeverity.Info);
        criticalPill.SetState(Strings.F("{0} Critical", critCount), critCount > 0 ? palette.Danger : palette.TextSecondary, critCount > 0 ? palette.DangerSoft : palette.SurfaceAlt);
        warningPill.SetState(Strings.F("{0} Warnings", warnCount), warnCount > 0 ? palette.Warning : palette.TextSecondary, warnCount > 0 ? palette.WarningSoft : palette.SurfaceAlt);
        infoPill.SetState(Strings.F("{0} Info", infoCount), palette.Accent, palette.AccentSoft);

        findingsGrid.Rows.Clear();
        foreach (var finding in currentFindings)
        {
            var idx = findingsGrid.Rows.Add(finding.Severity.ToString(), finding.Title, $"{finding.Detail}\r\n→ {finding.Recommendation}");
            findingsGrid.Rows[idx].Tag = finding;
        }

        var prevSelected = (adapterPicker.SelectedItem as AdapterChoice)?.Id ?? preferredAdapterId;
        adapterPicker.BeginUpdate();
        adapterPicker.Items.Clear();
        foreach (var item in currentSnapshot.Networks)
            adapterPicker.Items.Add(new AdapterChoice(item.Adapter.Id, $"{displayName(item.Adapter)} ({item.Adapter.Name}) — {item.Adapter.Kind}"));
        var matchIndex = 0;
        for (var i = 0; i < adapterPicker.Items.Count; i++)
        {
            if (adapterPicker.Items[i] is AdapterChoice choice && choice.Id == prevSelected) { matchIndex = i; break; }
        }
        if (adapterPicker.Items.Count > 0) adapterPicker.SelectedIndex = matchIndex;
        adapterPicker.EndUpdate();
        PopulateSelectedAdapter();

        routesGrid.Rows.Clear();
        var adapterLookup = currentSnapshot.Networks.ToDictionary(n => n.Adapter.Id, n => $"{displayName(n.Adapter)} ({n.Adapter.Name})");
        foreach (var route in currentRoutes.OrderBy(r => r.Key.Family).ThenBy(r => (ulong)r.InterfaceMetric + r.Metric))
        {
            var label = adapterLookup.TryGetValue(route.Key.AdapterId, out var name) ? name : route.Key.AdapterId;
            routesGrid.Rows.Add(
                label,
                route.Key.Family == 2 ? "IPv4" : "IPv6",
                route.Key.Gateway,
                route.InterfaceMetric,
                route.AutomaticMetric ? Strings.T("Auto") : Strings.T("Manual"),
                route.Metric,
                (ulong)route.InterfaceMetric + route.Metric);
        }

        footerStatus.Text = Strings.F("{0} finding(s) • {1} default route(s) • {2}", currentFindings.Count, currentRoutes.Count, currentSnapshot.RouteStatus);
    }

    private void ApplyRecommendedFixes()
    {
        if (suggestedSettings is null || onApplyTuning is null) return;
        if (MessageBox.Show(this, Strings.F("Apply recommended tuning?\n\n{0}", suggestedSummary), Strings.T("Apply Recommended Fixes"),
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            var validated = Preferences.Validate(suggestedSettings);
            onApplyTuning(validated);
            settings = validated.DeepCopy();
            PopulateAll();
            footerStatus.Text = $"Applied recommended tuning: {suggestedSummary}";
        }
        catch (Exception error)
        {
            footerStatus.Text = $"Could not apply tuning: {error.Message}";
        }
    }

    private void PopulateSelectedAdapter()
    {
        probesGrid.Rows.Clear();
        if (currentSnapshot is null || adapterPicker.SelectedItem is not AdapterChoice choice)
        {
            adapterSummary.Text = Strings.T("Select a connection to inspect its addresses, routes, and live HTTPS probes.");
            return;
        }
        var item = currentSnapshot.Networks.FirstOrDefault(n => n.Adapter.Id == choice.Id);
        if (item is null) return;
        preferredAdapterId = item.Adapter.Id;
        var a = item.Adapter;
        var q = item.Quality;
        var ips = a.Addresses.Length == 0 ? "None" : string.Join(", ", a.Addresses.Select(ip => ip.ToString()));
        var dns = a.DnsServers.Length == 0 ? "None" : string.Join(", ", a.DnsServers.Select(ip => ip.ToString()));
        var speedSetting = settings.SpeedEnabled && !(settings.Adapters.GetValueOrDefault(a.Id)?.DisableSpeed ?? false) ? "Enabled" : "Disabled";
        var streak = q is null ? "—" : $"Samples: {q.State.Samples}  •  Healthy: {q.State.Healthy}  •  Poor: {q.State.Poor}  •  Fail: {q.State.Failures}";
        var trafficStr = item.Traffic is null ? "" : $"  •  Session: {TrafficFormat.Volume(item.Traffic.SessionTotalBytes)}";
        var cap = settings.Adapters.GetValueOrDefault(a.Id)?.DataCapMb;
        var capStr = cap is > 0 ? $" / {cap:0.#} MB cap" : "";
        adapterSummary.Text =
            $"Interface: {a.Name}  •  Index #{a.Index}  •  Link: {(a.Up ? "Up" : "Down")}  •  DNS: {YesNo(q?.Dns)}  •  HTTPS: {YesNo(q?.Https)} (v4:{YesNo(q?.IPv4)} / v6:{YesNo(q?.IPv6)})  •  Speed: {speedSetting}{trafficStr}{capStr}\r\n" +
            $"{streak}   |   IPs: {ips}   |   DNS: {dns}";

        foreach (var probe in item.Probes)
        {
            var idx = probesGrid.Rows.Add(
                probe.Url,
                probe.Address,
                probe.Family == 2 ? "IPv4" : "IPv6",
                probe.Tcp ? "OK" : "Fail",
                probe.Https ? "OK" : "Fail",
                probe.Tcp ? $"{probe.RttMs:0.#} ms" : "—",
                probe.Detail);
            probesGrid.Rows[idx].Tag = probe;
        }
        probesGrid.EmptyMessage = !a.Eligible
            ? Strings.T("Adapter is disconnected or has no default route.")
            : Strings.T("No probe results yet. Click Run Fresh Check.");
    }

    private async Task CheckPublicIps()
    {
        publicIpButton.Enabled = false;
        footerStatus.Text = Strings.T("Checking direct and system/proxy public exit IP…");
        try
        {
            var selectedAdapter = currentSnapshot is not null && adapterPicker.SelectedItem is AdapterChoice choice
                ? currentSnapshot.Networks.FirstOrDefault(n => n.Adapter.Id == choice.Id)?.Adapter
                : null;
            var systemTask = Probes.CheckPublicIp(null, settings, CancellationToken.None);
            var directTask = selectedAdapter is { Eligible: true }
                ? Probes.CheckPublicIp(selectedAdapter, settings, CancellationToken.None)
                : Task.FromResult<PublicIpInfo?>(null);
            await Task.WhenAll(systemTask, directTask);
            var sys = await systemTask;
            var dir = await directTask;
            var sysText = sys is null ? "Unavailable" : $"{sys.Ip} ({sys.Country} / {sys.Colo})";
            var dirText = dir is null ? "Unavailable" : $"{dir.Ip} ({dir.Country} / {dir.Colo})";
            footerStatus.Text = $"System/Proxy IP: {sysText}   |   Direct ({selectedAdapter?.Name ?? "—"}): {dirText}";
        }
        catch (Exception error) { footerStatus.Text = $"Public IP check failed: {error.Message}"; }
        finally { publicIpButton.Enabled = true; }
    }

    private async Task RunFreshCheck()
    {
        runCheckButton.Enabled = false;
        footerStatus.Text = Strings.T("Running live network probes and route scan…");
        try
        {
            currentSnapshot = await refreshSnapshot();
            LoadRoutesSafe();
            PopulateAll();
            footerStatus.Text = Strings.F("Fresh diagnostic completed at {0}.", DateTimeOffset.Now.ToString("HH:mm:ss"));
        }
        catch (Exception error)
        {
            footerStatus.Text = $"Diagnostic check failed: {error.Message}";
        }
        finally
        {
            runCheckButton.Enabled = true;
        }
    }

    private void CopyReport()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"NetSwitch Diagnostic Summary ({DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss})");
            sb.AppendLine($"Route Status: {currentSnapshot?.RouteStatus ?? "Unknown"}");
            sb.AppendLine();
            sb.AppendLine("Findings:");
            foreach (var f in currentFindings)
                sb.AppendLine($"- [{f.Severity}] {f.Title}: {f.Detail} | Recommendation: {f.Recommendation}");
            if (currentSnapshot is not null)
            {
                sb.AppendLine();
                sb.AppendLine("Connections:");
                foreach (var n in currentSnapshot.Networks)
                {
                    sb.AppendLine($"- {displayName(n.Adapter)} ({n.Adapter.Name}, {n.Adapter.Kind}): Status={n.Quality?.Status.ToString() ?? "Unknown"}, Score={n.Quality?.State.Score?.ToString() ?? "—"}, Latency={n.Quality?.Latency?.ToString("0.#") ?? "—"} ms, Loss={n.Quality?.Loss?.ToString("0.#") ?? "—"}%");
                    foreach (var p in n.Probes)
                        sb.AppendLine($"    • {p.Url} [{p.Address}] TCP={p.Tcp} HTTPS={p.Https} RTT={p.RttMs:0.#}ms ({p.Detail})");
                }
            }
            Clipboard.SetText(sb.ToString());
            footerStatus.Text = "Diagnostic summary copied to clipboard.";
        }
        catch (Exception error) { footerStatus.Text = $"Could not copy report: {error.Message}"; }
    }

    private void ExportJson()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Export NetSwitch Diagnostic Report",
            Filter = "JSON files (*.json)|*.json",
            FileName = $"netswitch-diagnostic-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var payload = new
            {
                At = DateTimeOffset.UtcNow,
                RouteStatus = currentSnapshot?.RouteStatus,
                Overlay = currentSnapshot?.Overlay,
                OverlayManaged = currentSnapshot?.OverlayManaged,
                RecoveryPending = isRecoveryPending(),
                Findings = currentFindings,
                Routes = currentRoutes,
                Connections = currentSnapshot?.Networks.Select(n => new
                {
                    DisplayName = displayName(n.Adapter),
                    n.Adapter.Name,
                    n.Adapter.Kind,
                    n.Adapter.Index,
                    n.Adapter.Up,
                    n.Adapter.Eligible,
                    HasGlobalIPv6 = WindowsNetwork.HasGlobalIPv6(n.Adapter),
                    n.Quality,
                    n.Probes
                })
            };
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(payload, JsonOptions));
            footerStatus.Text = $"Exported diagnostic JSON to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception error) { footerStatus.Text = $"Export failed: {error.Message}"; }
    }

    private void PaintFindingsCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != 0 || findingsGrid.Rows[e.RowIndex].Tag is not DiagnosticFinding finding) return;
        e.PaintBackground(e.ClipBounds, (e.State & DataGridViewElementStates.Selected) != 0);
        var (fill, fg) = finding.Severity switch
        {
            DiagnosticSeverity.Critical => (palette.DangerSoft, palette.Danger),
            DiagnosticSeverity.Warning => (palette.WarningSoft, palette.Warning),
            _ => (palette.AccentSoft, palette.Accent)
        };
        UiDraw.DrawBadge(e.Graphics!, e.CellBounds, Strings.T(finding.Severity.ToString()), badgeFont, fill, fg);
        e.Handled = true;
    }

    private void PaintProbeCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex is not (3 or 4) || probesGrid.Rows[e.RowIndex].Tag is not ProbeEndpointSnapshot probe) return;
        e.PaintBackground(e.ClipBounds, (e.State & DataGridViewElementStates.Selected) != 0);
        var ok = e.ColumnIndex == 3 ? probe.Tcp : probe.Https;
        UiDraw.DrawBadge(e.Graphics!, e.CellBounds, Strings.T(ok ? "OK" : "Fail"), badgeFont,
            ok ? palette.SuccessSoft : palette.DangerSoft, ok ? palette.Success : palette.Danger);
        e.Handled = true;
    }

    private static string YesNo(bool? value) => value == true ? Strings.T("OK") : value == false ? Strings.T("No") : "—";

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            dialogIcon?.Dispose();
            boldCellFont.Dispose();
            sectionLabelFont.Dispose();
            adapterSummaryFont.Dispose();
            badgeFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed record AdapterChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }
}
