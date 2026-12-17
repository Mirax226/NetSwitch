using System.Diagnostics;
using System.Text;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class InsightsDialog : Form
{
    private readonly ThemePalette palette;
    private readonly Settings settings;
    private readonly MonitorSnapshot? snapshot;
    private readonly UsageHistoryStore usageStore;
    private readonly AppUsageStore appUsageStore;
    private readonly UptimeTracker uptimeTracker;
    private readonly IReadOnlyDictionary<string, GatewayCheckResult> gatewayResults;
    private readonly IReadOnlyDictionary<string, CaptivePortalResult> portalResults;
    private readonly ProxyHealthResult? proxyHealth;
    private readonly IReadOnlyList<SwitchEvent> switchEvents;
    private readonly Func<Adapter, string> displayName;
    private readonly Action? onResetUsage;

    private readonly Icon? dialogIcon;
    private readonly Font titleFont = new("Segoe UI Bold", 14.5f, FontStyle.Bold);
    private readonly Font sectionFont = new("Segoe UI Semibold", 9.5f);
    private readonly Font descFont = new("Segoe UI", 8.25f);
    private readonly Font gridHeaderFont = new("Segoe UI Semibold", 8.75f);
    private readonly Font boldFont = new("Segoe UI Semibold", 9f);
    private readonly Font badgeFont = new("Segoe UI Semibold", 8.25f);

    // Tab 1: App Usage & Data
    private readonly SegmentedBar rangeBar = new(Strings.T("Today"), Strings.T("7 Days"), Strings.T("30 Days"), Strings.T("All Time"));
    private readonly ComboBox usageNetworkFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly Label usageSummaryLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly SmoothGrid appUsageGrid = new() { Dock = DockStyle.Fill };

    // Tab 2: Uptime & Health
    private readonly Label proxyStatusLabel = new() { AutoSize = true };
    private readonly FlowLayoutPanel uptimeStack = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };

    // Tab 3: DNS Benchmark & Switcher
    private readonly ComboBox dnsAdapterPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ComboBox dnsCategoryPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly RoundedButton runDnsButton = new() { Text = Strings.T("Benchmark DNS"), Variant = ButtonVariant.Primary };
    private readonly RoundedButton applyDnsButton = new() { Text = Strings.T("Apply Selected DNS") };
    private readonly RoundedButton resetDnsButton = new() { Text = Strings.T("Reset to DHCP"), Variant = ButtonVariant.Ghost };
    private readonly RoundedButton flushDnsButton = new() { Text = Strings.T("Flush Cache"), Variant = ButtonVariant.Ghost };
    private readonly SmoothGrid dnsGrid = new() { Dock = DockStyle.Fill };
    private readonly Label dnsStatusLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private DnsBenchmarkResult[] lastDnsResults = [];

    // Tab 4: ISP Benchmark & Bufferbloat
    private readonly RoundedButton runBenchmarkButton = new() { Text = Strings.T("Compare All Networks"), Variant = ButtonVariant.Primary };
    private readonly Label benchmarkWinnerLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly SmoothGrid benchmarkGrid = new() { Dock = DockStyle.Fill };

    // Tab 5: Quality Optimizer & Hop Trace
    private readonly RoundedButton inspectOptButton = new() { Text = Strings.T("Inspect Quality"), Variant = ButtonVariant.Ghost };
    private readonly RoundedButton applyOptButton = new() { Text = Strings.T("Apply Safe Tweaks"), Variant = ButtonVariant.Primary };
    private readonly RoundedButton restoreOptButton = new() { Text = Strings.T("Restore Windows Defaults"), Variant = ButtonVariant.Ghost };
    private readonly SmoothGrid optimizerGrid = new() { Dock = DockStyle.Fill };
    private readonly TextBox traceHostInput = new() { Text = "1.1.1.1", Width = 190, BorderStyle = BorderStyle.FixedSingle };
    private readonly RoundedButton runTraceButton = new() { Text = Strings.T("Trace Hops"), Variant = ButtonVariant.Primary };
    private readonly SmoothGrid traceGrid = new() { Dock = DockStyle.Fill };
    private readonly Label optimizerStatusLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };

    internal InsightsDialog(
        Settings settings,
        MonitorSnapshot? snapshot,
        UsageHistoryStore usageStore,
        AppUsageStore appUsageStore,
        UptimeTracker uptimeTracker,
        IReadOnlyDictionary<string, GatewayCheckResult> gatewayResults,
        IReadOnlyDictionary<string, CaptivePortalResult> portalResults,
        ProxyHealthResult? proxyHealth,
        IReadOnlyList<SwitchEvent> switchEvents,
        Func<Adapter, string> displayName,
        bool dark,
        Action? onResetUsage = null)
    {
        this.settings = settings;
        this.snapshot = snapshot;
        this.usageStore = usageStore;
        this.appUsageStore = appUsageStore;
        this.uptimeTracker = uptimeTracker;
        this.gatewayResults = gatewayResults;
        this.portalResults = portalResults;
        this.proxyHealth = proxyHealth;
        this.switchEvents = switchEvents;
        this.displayName = displayName;
        this.onResetUsage = onResetUsage;
        palette = ThemePalette.For(dark);

        Text = Strings.T("NetSwitch Insights & Network Tools");
        dialogIcon = BrandIcons.LoadAppIcon();
        if (dialogIcon is not null) Icon = dialogIcon;
        Font = new("Segoe UI", 9.25f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        DoubleBuffered = true;
        ThemePalette.FitToScreen(this, 960, 660, 740, 520);

        Build();
        RefreshAppUsage();
        PopulateUptime();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16, 12, 16, 12), ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 50)));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 44)));
        Controls.Add(root);

        // Header
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0) };
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        header.ColumnStyles.Add(new(SizeType.AutoSize));

        var titleStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new(0) };
        titleStack.Controls.Add(new Label { Text = Strings.T("Insights & Network Tools"), UseMnemonic = false, AutoSize = true, Font = titleFont, ForeColor = palette.TextPrimary, Margin = new(0) });
        titleStack.Controls.Add(new Label { Text = Strings.T("Per-app usage reports, 24h uptime timeline, DNS benchmark, bufferbloat compare, and safe quality optimizer."), AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0) });
        header.Controls.Add(titleStack, 0, 0);

        var exportHtmlBtn = new RoundedButton { Text = Strings.T("Export HTML Report"), Variant = ButtonVariant.Ghost };
        exportHtmlBtn.ApplyTheme(palette);
        exportHtmlBtn.Margin = new(8, 8, 0, 0);
        exportHtmlBtn.Click += (_, _) => ExportHtmlReport();
        header.Controls.Add(exportHtmlBtn, 1, 0);
        root.Controls.Add(header, 0, 0);

        // Tabs
        var tabs = new FluentTabControl { Dock = DockStyle.Fill };
        tabs.ApplyTheme(palette);
        tabs.TabPages.Add(BuildAppUsageTab());
        tabs.TabPages.Add(BuildUptimeTab());
        tabs.TabPages.Add(BuildDnsTab());
        tabs.TabPages.Add(BuildBenchmarkTab());
        tabs.TabPages.Add(BuildOptimizerTab());
        root.Controls.Add(tabs, 0, 1);

        // Footer
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 6, 0, 0), Margin = new(0) };
        var closeBtn = new RoundedButton { Text = Strings.T("Close"), DialogResult = DialogResult.OK, Variant = ButtonVariant.Default };
        closeBtn.ApplyTheme(palette);
        footer.Controls.Add(closeBtn);
        CancelButton = closeBtn;
        root.Controls.Add(footer, 0, 2);
    }

    private TabPage BuildAppUsageTab()
    {
        var page = new TabPage(Strings.T("App Usage & Data")) { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(0, 8, 0, 0) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 30)));
        layout.RowStyles.Add(new(SizeType.Percent, 100));

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Margin = new(0, 0, 0, 6) };
        rangeBar.ApplyTheme(palette);
        rangeBar.SelectedIndex = 0;
        rangeBar.Margin = new(0, 2, 12, 2);
        rangeBar.SelectedIndexChanged += (_, _) => RefreshAppUsage();

        StyleComboBox(usageNetworkFilter);
        usageNetworkFilter.Margin = new(0, 4, 12, 2);
        usageNetworkFilter.Items.Add(new FilterChoice(null, Strings.T("All Networks")));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (snapshot is not null)
        {
            foreach (var n in snapshot.Networks)
                if (seen.Add(n.Adapter.Id))
                    usageNetworkFilter.Items.Add(new FilterChoice(n.Adapter.Id, displayName(n.Adapter)));
        }
        foreach (var (id, name) in appUsageStore.KnownAdapters())
            if (seen.Add(id))
                usageNetworkFilter.Items.Add(new FilterChoice(id, name));
        usageNetworkFilter.SelectedIndex = 0;
        usageNetworkFilter.SelectedIndexChanged += (_, _) => RefreshAppUsage();

        var resetBtn = new RoundedButton { Text = Strings.T("Reset Usage"), Variant = ButtonVariant.Ghost };
        resetBtn.ApplyTheme(palette);
        resetBtn.Margin = new(0, 2, 0, 2);
        resetBtn.Click += (_, _) =>
        {
            if (MessageBox.Show(this, Strings.T("Clear recorded historical network and app usage data?"), Strings.T("Reset Usage"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                onResetUsage?.Invoke();
                RefreshAppUsage();
            }
        };

        bar.Controls.AddRange([rangeBar, usageNetworkFilter, resetBtn]);
        layout.Controls.Add(bar, 0, 0);

        usageSummaryLabel.Font = boldFont;
        usageSummaryLabel.ForeColor = palette.TextSecondary;
        layout.Controls.Add(usageSummaryLabel, 0, 1);

        var gridCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(8) };
        gridCard.ApplyTheme(palette);
        StyleGrid(appUsageGrid);
        appUsageGrid.EmptyMessage = Strings.T("No application traffic recorded for this range yet. Usage populates automatically as traffic flows.");
        appUsageGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "App", HeaderText = Strings.T("Application"), FillWeight = 28, SortMode = DataGridViewColumnSortMode.NotSortable });
        appUsageGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Down", HeaderText = Strings.T("Download"), FillWeight = 16, SortMode = DataGridViewColumnSortMode.NotSortable });
        appUsageGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Up", HeaderText = Strings.T("Upload"), FillWeight = 16, SortMode = DataGridViewColumnSortMode.NotSortable });
        appUsageGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Total", HeaderText = Strings.T("Total"), FillWeight = 16, SortMode = DataGridViewColumnSortMode.NotSortable });
        appUsageGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Share", HeaderText = Strings.T("Share"), FillWeight = 24, SortMode = DataGridViewColumnSortMode.NotSortable });
        appUsageGrid.CellPainting += PaintUsageShareCell;
        gridCard.Controls.Add(appUsageGrid);
        layout.Controls.Add(gridCard, 0, 2);

        page.Controls.Add(layout);
        return page;
    }

    private void RefreshAppUsage()
    {
        var range = (UsageRange)Math.Clamp(rangeBar.SelectedIndex, 0, 3);
        var selectedFilter = (usageNetworkFilter.SelectedItem as FilterChoice)?.Id;
        var now = DateTimeOffset.UtcNow;
        var rows = appUsageStore.Query(range, selectedFilter, now);

        appUsageGrid.Rows.Clear();
        long totalRx = 0, totalTx = 0;
        foreach (var r in rows)
        {
            totalRx += r.RxBytes;
            totalTx += r.TxBytes;
            var idx = appUsageGrid.Rows.Add(r.AppName, TrafficFormat.Volume(r.RxBytes), TrafficFormat.Volume(r.TxBytes), TrafficFormat.Volume(r.TotalBytes), $"{r.SharePercent:0.#}%");
            appUsageGrid.Rows[idx].Tag = r.SharePercent;
            appUsageGrid.Rows[idx].Height = ThemePalette.Scale(this, 36);
        }

        var topApp = rows.FirstOrDefault()?.AppName ?? "—";
        var netTotal = selectedFilter is null
            ? usageStore.AdapterSummary(range, now).Sum(a => a.TotalBytes)
            : usageStore.TotalBytes(selectedFilter, range, now);
        var displayedTotal = Math.Max(netTotal, totalRx + totalTx);
        usageSummaryLabel.Text = Strings.F("Total: {0}  •  ↓ {1}  ↑ {2}  •  Top App: {3}",
            TrafficFormat.Volume(displayedTotal), TrafficFormat.Volume(totalRx), TrafficFormat.Volume(totalTx), topApp);
    }

    private void PaintUsageShareCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != 4 || appUsageGrid.Rows[e.RowIndex].Tag is not double pct) return;
        e.PaintBackground(e.ClipBounds, (e.State & DataGridViewElementStates.Selected) != 0);
        var pad = ThemePalette.Scale(this, 8);
        var labelW = ThemePalette.Scale(this, 44);
        var barW = Math.Max(20, e.CellBounds.Width - pad * 2 - labelW - 6);
        var barH = Math.Max(5, ThemePalette.Scale(this, 6));
        var barY = e.CellBounds.Y + (e.CellBounds.Height - barH) / 2;
        var trackRect = new Rectangle(e.CellBounds.X + pad, barY, barW, barH);
        using (var track = UiDraw.RoundedRect(trackRect, barH / 2))
        using (var tb = new SolidBrush(palette.Border))
            e.Graphics!.FillPath(tb, track);
        var fillW = Math.Max(barH, (int)Math.Round(barW * Math.Clamp(pct, 0, 100) / 100.0));
        using (var fill = UiDraw.RoundedRect(new Rectangle(trackRect.X, trackRect.Y, Math.Min(barW, fillW), barH), barH / 2))
        using (var fb = new SolidBrush(palette.Accent))
            e.Graphics!.FillPath(fb, fill);
        TextRenderer.DrawText(e.Graphics!, $"{pct:0.#}%", descFont,
            new Rectangle(trackRect.Right + 6, e.CellBounds.Y, labelW, e.CellBounds.Height),
            palette.TextSecondary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        e.Handled = true;
    }

    private TabPage BuildUptimeTab()
    {
        var page = new TabPage(Strings.T("Uptime & Health")) { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(0, 8, 0, 0) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));

        var proxyCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 10, 14, 10), Margin = new(0, 0, 0, 10) };
        proxyCard.ApplyTheme(palette);
        proxyStatusLabel.Font = boldFont;
        proxyStatusLabel.ForeColor = palette.TextPrimary;
        proxyStatusLabel.BackColor = palette.Surface;
        proxyCard.Controls.Add(proxyStatusLabel);
        layout.Controls.Add(proxyCard, 0, 0);

        uptimeStack.BackColor = palette.Canvas;
        uptimeStack.SizeChanged += (_, _) =>
        {
            var cardW = Math.Max(360, uptimeStack.ClientSize.Width - ThemePalette.Scale(this, 24));
            foreach (Control c in uptimeStack.Controls)
                if (c is CardPanel) c.Width = cardW;
        };
        layout.Controls.Add(uptimeStack, 0, 1);
        page.Controls.Add(layout);
        return page;
    }

    private void PopulateUptime()
    {
        proxyStatusLabel.Text = proxyHealth is { } ph
            ? Strings.F("System / Proxy Egress: {0} — {1}", Strings.T(ph.Reachable ? "Healthy" : "Unreachable"), ph.Detail)
            : Strings.T("System / Proxy Egress: Waiting for next check…");
        proxyStatusLabel.ForeColor = proxyHealth is { Reachable: true } ? palette.Success :
            proxyHealth is { Reachable: false } ? palette.Danger : palette.TextSecondary;

        foreach (var old in uptimeStack.Controls.Cast<Control>().ToArray()) old.Dispose();
        uptimeStack.Controls.Clear();
        var networks = snapshot?.Networks ?? [];
        var now = DateTimeOffset.UtcNow;
        if (networks.Length == 0)
        {
            uptimeStack.Controls.Add(new Label { Text = Strings.T("No physical adapters detected yet."), AutoSize = true, ForeColor = palette.TextMuted, Margin = new(6) });
            return;
        }

        foreach (var item in networks)
        {
            var summary = uptimeTracker.Summarize(item.Adapter.Id, now);
            var gwText = gatewayResults.TryGetValue(item.Adapter.Id, out var gw)
                ? (gw.Reachable ? Strings.F("Router OK ({0} ms)", $"{gw.RttMs:0}") : gw.GatewayIp is null ? Strings.T("No Gateway") : Strings.F("Router Unreachable ({0})", gw.GatewayIp))
                : Strings.T("Router —");
            var portalText = portalResults.TryGetValue(item.Adapter.Id, out var cp) && cp.Detected ? Strings.T("  •  Captive Portal Detected!") : "";
            var todayVol = TrafficFormat.Volume(usageStore.TotalBytes(item.Adapter.Id, UsageRange.Today, now));
            var monthVol = TrafficFormat.Volume(usageStore.TotalBytes(item.Adapter.Id, UsageRange.Days30, now));

            var cardW = Math.Max(360, (uptimeStack.ClientSize.Width > 0 ? uptimeStack.ClientSize.Width : ThemePalette.Scale(this, 880)) - ThemePalette.Scale(this, 24));
            var card = new CardPanel { Width = cardW, Height = ThemePalette.Scale(this, 88), Padding = new(14, 10, 14, 10), Margin = new(0, 0, 0, 10) };
            card.ApplyTheme(palette);
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = ThemePalette.Scale(this, 24), ColumnCount = 2, BackColor = palette.Surface };
            top.ColumnStyles.Add(new(SizeType.Percent, 100));
            top.ColumnStyles.Add(new(SizeType.AutoSize));
            top.Controls.Add(new Label { Text = $"{displayName(item.Adapter)}  ({Strings.T(item.Adapter.Kind)})", Dock = DockStyle.Fill, Font = boldFont, ForeColor = palette.TextPrimary, BackColor = palette.Surface }, 0, 0);
            top.Controls.Add(new Label
            {
                Text = summary.TotalSamples > 0 ? Strings.F("24h Uptime: {0}%  •  Outages: {1}", $"{summary.UptimePercent:0.#}", summary.OutageCount) : Strings.T("Collecting 24h uptime…"),
                AutoSize = true, Font = boldFont, ForeColor = summary.UptimePercent >= 98 ? palette.Success : summary.TotalSamples == 0 ? palette.TextMuted : palette.Warning, BackColor = palette.Surface
            }, 1, 0);

            var sub = new Label
            {
                Text = Strings.F("{0}{1}  •  Today: {2}  •  30d: {3}", gwText, portalText, todayVol, monthVol),
                Dock = DockStyle.Top, Height = ThemePalette.Scale(this, 20), Font = descFont, ForeColor = palette.TextSecondary, BackColor = palette.Surface
            };
            var bar = new UptimeTimelineBar { Dock = DockStyle.Bottom, Height = ThemePalette.Scale(this, 22) };
            bar.ApplyTheme(palette);
            bar.SetStates(summary.Timeline);

            card.Controls.Add(bar);
            card.Controls.Add(sub);
            card.Controls.Add(top);
            uptimeStack.Controls.Add(card);
        }
    }

    private TabPage BuildDnsTab()
    {
        var page = new TabPage(Strings.T("DNS Benchmark")) { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(0, 8, 0, 0) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 28)));

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Margin = new(0, 0, 0, 8) };
        StyleComboBox(dnsAdapterPicker);
        dnsAdapterPicker.Margin = new(0, 4, 8, 2);
        if (snapshot is not null)
        {
            foreach (var n in snapshot.Networks.Where(n => n.Adapter.Eligible))
                dnsAdapterPicker.Items.Add(new AdapterItem(n.Adapter, displayName(n.Adapter)));
            if (dnsAdapterPicker.Items.Count > 0) dnsAdapterPicker.SelectedIndex = 0;
        }

        StyleComboBox(dnsCategoryPicker);
        dnsCategoryPicker.Margin = new(0, 4, 8, 2);
        dnsCategoryPicker.Items.AddRange([
            new CategoryChoice("All Categories", Strings.T("All Categories")),
            new CategoryChoice("General", Strings.T("General")),
            new CategoryChoice("Ad-Blocking", Strings.T("Ad-Blocking")),
            new CategoryChoice("Gaming / Bypass", Strings.T("Gaming / Bypass"))
        ]);
        dnsCategoryPicker.SelectedIndex = 0;

        foreach (var btn in new[] { runDnsButton, applyDnsButton, resetDnsButton, flushDnsButton })
        {
            btn.ApplyTheme(palette);
            btn.Margin = new(0, 2, 6, 2);
        }
        runDnsButton.Click += async (_, _) => await RunDnsBenchmarkAsync();
        applyDnsButton.Click += (_, _) => ApplySelectedDns();
        resetDnsButton.Click += (_, _) => ResetSelectedDns();
        flushDnsButton.Click += (_, _) => { NetworkTools.FlushDns(); dnsStatusLabel.Text = Strings.T("Windows DNS resolver cache flushed."); };
        bar.Controls.AddRange([dnsAdapterPicker, dnsCategoryPicker, runDnsButton, applyDnsButton, resetDnsButton, flushDnsButton]);
        layout.Controls.Add(bar, 0, 0);

        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new(8) };
        card.ApplyTheme(palette);
        StyleGrid(dnsGrid);
        dnsGrid.EmptyMessage = Strings.T("Select a network adapter and click 'Benchmark DNS' to test real DNS latency directly on that link.");
        dnsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Provider", HeaderText = Strings.T("DNS Provider"), FillWeight = 22, SortMode = DataGridViewColumnSortMode.NotSortable });
        dnsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Category", HeaderText = Strings.T("Category"), FillWeight = 18, SortMode = DataGridViewColumnSortMode.NotSortable });
        dnsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Primary", HeaderText = Strings.T("Primary IP"), FillWeight = 18, SortMode = DataGridViewColumnSortMode.NotSortable });
        dnsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Secondary", HeaderText = Strings.T("Secondary IP"), FillWeight = 18, SortMode = DataGridViewColumnSortMode.NotSortable });
        dnsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "AvgMs", HeaderText = Strings.T("Avg Latency"), FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        dnsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = Strings.T("Status"), FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        foreach (var p in DnsCatalog.Presets)
        {
            var idx = dnsGrid.Rows.Add(p.Name, Strings.T(p.Category), p.PrimaryV4, p.SecondaryV4, "—", Strings.T("Ready"));
            dnsGrid.Rows[idx].Tag = p;
            dnsGrid.Rows[idx].Height = ThemePalette.Scale(this, 34);
        }
        card.Controls.Add(dnsGrid);
        layout.Controls.Add(card, 0, 1);

        dnsStatusLabel.Font = descFont;
        dnsStatusLabel.ForeColor = palette.TextSecondary;
        dnsStatusLabel.Text = Strings.T("Tests are bound directly to the selected physical adapter (works alongside proxies/VPNs).");
        layout.Controls.Add(dnsStatusLabel, 0, 2);

        page.Controls.Add(layout);
        return page;
    }

    private async Task RunDnsBenchmarkAsync()
    {
        if (dnsAdapterPicker.SelectedItem is not AdapterItem item) { dnsStatusLabel.Text = Strings.T("No eligible adapter available."); return; }
        runDnsButton.Enabled = false;
        dnsStatusLabel.Text = Strings.F("Benchmarking DNS servers directly on {0}…", item.Label);
        try
        {
            var cat = (dnsCategoryPicker.SelectedItem as CategoryChoice)?.Key ?? "All Categories";
            var list = cat == "All Categories"
                ? DnsCatalog.Presets
                : DnsCatalog.Presets.Where(p => p.Category == cat).ToArray();
            lastDnsResults = await Task.Run(() => NetworkTools.BenchmarkDnsAsync(item.Adapter, list, settings.TimeoutMs, CancellationToken.None));
            dnsGrid.Rows.Clear();
            foreach (var r in lastDnsResults)
            {
                var idx = dnsGrid.Rows.Add(
                    r.Preset.Name, Strings.T(r.Preset.Category), r.Preset.PrimaryV4, r.Preset.SecondaryV4,
                    r.AvgMs.HasValue ? $"{r.AvgMs.Value:0.#} ms" : "—",
                    r.Reachable ? $"{Strings.T("OK")} ({r.SuccessCount}/{r.TotalCount})" : Strings.T("Timeout"));
                dnsGrid.Rows[idx].Tag = r.Preset;
                dnsGrid.Rows[idx].Height = ThemePalette.Scale(this, 34);
            }
            var best = lastDnsResults.FirstOrDefault(r => r.Reachable);
            dnsStatusLabel.Text = best is not null
                ? Strings.F("Fastest DNS on {0}: {1} ({2} ms) — select any row and click Apply Selected DNS.", item.Label, best.Preset.Name, $"{best.AvgMs:0.#}")
                : Strings.F("No DNS servers responded on {0}.", item.Label);
        }
        catch (Exception ex) { dnsStatusLabel.Text = $"DNS benchmark error: {ex.Message}"; }
        finally { runDnsButton.Enabled = true; }
    }

    private void ApplySelectedDns()
    {
        if (dnsAdapterPicker.SelectedItem is not AdapterItem item) return;
        if (dnsGrid.SelectedRows.Count == 0 || dnsGrid.SelectedRows[0].Tag is not DnsPreset preset)
        {
            dnsStatusLabel.Text = Strings.T("Select a DNS provider row first.");
            return;
        }
        var (_, msg) = NetworkTools.ApplyAdapterDns(item.Adapter, preset);
        dnsStatusLabel.Text = msg;
    }

    private void ResetSelectedDns()
    {
        if (dnsAdapterPicker.SelectedItem is not AdapterItem item) return;
        var (_, msg) = NetworkTools.ApplyAdapterDns(item.Adapter, null);
        dnsStatusLabel.Text = msg;
    }

    private TabPage BuildBenchmarkTab()
    {
        var page = new TabPage(Strings.T("ISP & Bufferbloat")) { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(0, 8, 0, 0) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 30)));

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 8) };
        runBenchmarkButton.ApplyTheme(palette);
        runBenchmarkButton.Click += async (_, _) => await RunIspCompareAsync();
        bar.Controls.Add(runBenchmarkButton);
        layout.Controls.Add(bar, 0, 0);

        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new(8) };
        card.ApplyTheme(palette);
        StyleGrid(benchmarkGrid);
        benchmarkGrid.EmptyMessage = Strings.T("Click 'Compare All Networks' to test idle vs loaded latency (Bufferbloat A+..F), speed, DNS, and your custom watchlist side-by-side.");
        benchmarkGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Net", HeaderText = Strings.T("Connection"), FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        benchmarkGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Idle", HeaderText = Strings.T("Idle RTT"), FillWeight = 11, SortMode = DataGridViewColumnSortMode.NotSortable });
        benchmarkGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Loaded", HeaderText = Strings.T("Loaded RTT"), FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        benchmarkGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Grade", HeaderText = Strings.T("Bufferbloat"), FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        benchmarkGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Speed", HeaderText = Strings.T("Speed"), FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        benchmarkGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Dns", HeaderText = "DNS", FillWeight = 10, SortMode = DataGridViewColumnSortMode.NotSortable });
        benchmarkGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Watch", HeaderText = Strings.T("Watchlist"), FillWeight = 23, SortMode = DataGridViewColumnSortMode.NotSortable });
        card.Controls.Add(benchmarkGrid);
        layout.Controls.Add(card, 0, 1);

        benchmarkWinnerLabel.Font = boldFont;
        benchmarkWinnerLabel.ForeColor = palette.Success;
        benchmarkWinnerLabel.Text = Strings.T("Ready to benchmark all eligible connections.");
        layout.Controls.Add(benchmarkWinnerLabel, 0, 2);

        page.Controls.Add(layout);
        return page;
    }

    private async Task RunIspCompareAsync()
    {
        if (snapshot is null) return;
        runBenchmarkButton.Enabled = false;
        benchmarkWinnerLabel.ForeColor = palette.TextSecondary;
        benchmarkWinnerLabel.Text = Strings.T("Running side-by-side Bufferbloat, Speed, DNS, and Watchlist tests…");
        try
        {
            var adapters = snapshot.Networks.Select(n => n.Adapter).ToArray();
            var rows = await Task.Run(() => NetworkTools.RunIspBenchmarkAsync(adapters, displayName, settings, CancellationToken.None));
            benchmarkGrid.Rows.Clear();
            foreach (var r in rows)
            {
                var idx = benchmarkGrid.Rows.Add(
                    r.Name,
                    r.IdleMs.HasValue ? $"{r.IdleMs.Value:0.#} ms" : "—",
                    r.LoadedMs.HasValue ? $"{r.LoadedMs.Value:0.#} ms" : "—",
                    r.BufferbloatGrade,
                    r.SpeedMbps.HasValue ? $"{r.SpeedMbps.Value:0.#} Mb/s" : "—",
                    r.DnsMs.HasValue ? $"{r.DnsMs.Value:0.#} ms" : "—",
                    r.WatchlistSummary);
                benchmarkGrid.Rows[idx].Height = ThemePalette.Scale(this, 36);
            }
            var bestGame = rows.Where(r => r.IdleMs.HasValue).OrderBy(r => r.LoadedMs ?? double.MaxValue).FirstOrDefault();
            var bestDl = rows.Where(r => r.SpeedMbps.HasValue).OrderByDescending(r => r.SpeedMbps).FirstOrDefault();
            benchmarkWinnerLabel.ForeColor = palette.Success;
            benchmarkWinnerLabel.Text = Strings.F("Best for Gaming/Calls: {0} ({1})  •  Best for Downloads: {2}",
                bestGame?.Name ?? "—", bestGame?.BufferbloatGrade ?? "—", bestDl?.Name ?? "—");
        }
        catch (Exception ex) { benchmarkWinnerLabel.Text = $"Benchmark failed: {ex.Message}"; }
        finally { runBenchmarkButton.Enabled = true; }
    }

    private TabPage BuildOptimizerTab()
    {
        var page = new TabPage(Strings.T("Optimizer & Hops")) { BackColor = palette.Canvas, ForeColor = palette.TextPrimary, Padding = new(0, 8, 0, 0) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 48));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 52));
        layout.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 26)));

        var optBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 0, 0, 6) };
        foreach (var btn in new[] { inspectOptButton, applyOptButton, restoreOptButton })
        {
            btn.ApplyTheme(palette);
            btn.Margin = new(0, 0, 8, 0);
        }
        inspectOptButton.Click += async (_, _) => await RunOptimizerInspectAsync();
        applyOptButton.Click += (_, _) =>
        {
            var active = snapshot?.Networks.FirstOrDefault(n => n.Adapter.Id == snapshot.Active)?.Adapter;
            var bestDns = lastDnsResults.FirstOrDefault(r => r.Reachable)?.Preset;
            var (_, msg) = NetworkTools.ApplySafeTweaks(active, bestDns, Preferences.OptimizerJournal);
            optimizerStatusLabel.Text = msg;
        };
        restoreOptButton.Click += (_, _) =>
        {
            var (_, msg) = NetworkTools.RestoreOptimizerJournal(Preferences.OptimizerJournal);
            optimizerStatusLabel.Text = msg;
        };
        optBar.Controls.AddRange([inspectOptButton, applyOptButton, restoreOptButton]);
        layout.Controls.Add(optBar, 0, 0);

        var optCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(8), Margin = new(0, 0, 0, 8) };
        optCard.ApplyTheme(palette);
        StyleGrid(optimizerGrid);
        optimizerGrid.EmptyMessage = Strings.T("Click 'Inspect Quality' to audit TCP Auto-Tuning, Path MTU, DNS speed, and DNS cache with safe one-click rollback.");
        optimizerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Item", HeaderText = Strings.T("Network Check"), FillWeight = 24, SortMode = DataGridViewColumnSortMode.NotSortable });
        optimizerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "State", HeaderText = Strings.T("Current State"), FillWeight = 24, SortMode = DataGridViewColumnSortMode.NotSortable });
        optimizerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rec", HeaderText = Strings.T("Recommendation"), FillWeight = 52, SortMode = DataGridViewColumnSortMode.NotSortable });
        optCard.Controls.Add(optimizerGrid);
        layout.Controls.Add(optCard, 0, 1);

        var traceBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new(0, 2, 0, 6) };
        traceBar.Controls.Add(new Label { Text = Strings.T("Visual Hop Inspector Target:"), AutoSize = true, Font = sectionFont, ForeColor = palette.TextPrimary, Margin = new(0, 7, 8, 0) });
        traceHostInput.BackColor = palette.SurfaceAlt;
        traceHostInput.ForeColor = palette.TextPrimary;
        traceHostInput.Margin = new(0, 5, 8, 0);
        runTraceButton.ApplyTheme(palette);
        runTraceButton.Click += async (_, _) => await RunHopTraceAsync();
        traceBar.Controls.AddRange([traceHostInput, runTraceButton]);
        layout.Controls.Add(traceBar, 0, 2);

        var traceCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(8) };
        traceCard.ApplyTheme(palette);
        StyleGrid(traceGrid);
        traceGrid.EmptyMessage = Strings.T("Enter a host or IP (e.g. 1.1.1.1 or 8.8.8.8) and click 'Trace Hops' to pinpoint where latency occurs.");
        traceGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Hop", HeaderText = Strings.T("Hop"), FillWeight = 10, SortMode = DataGridViewColumnSortMode.NotSortable });
        traceGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Role", HeaderText = Strings.T("Layer"), FillWeight = 26, SortMode = DataGridViewColumnSortMode.NotSortable });
        traceGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Addr", HeaderText = Strings.T("Address"), FillWeight = 34, SortMode = DataGridViewColumnSortMode.NotSortable });
        traceGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rtt", HeaderText = Strings.T("Latency"), FillWeight = 30, SortMode = DataGridViewColumnSortMode.NotSortable });
        traceCard.Controls.Add(traceGrid);
        layout.Controls.Add(traceCard, 0, 3);

        optimizerStatusLabel.Font = descFont;
        optimizerStatusLabel.ForeColor = palette.TextSecondary;
        optimizerStatusLabel.Text = Strings.T("All network tweaks are journaled and reversible with 'Restore Windows Defaults'.");
        layout.Controls.Add(optimizerStatusLabel, 0, 4);

        page.Controls.Add(layout);
        return page;
    }

    private async Task RunOptimizerInspectAsync()
    {
        inspectOptButton.Enabled = false;
        optimizerStatusLabel.Text = Strings.T("Inspecting Windows TCP Auto-Tuning, Path MTU, and DNS…");
        try
        {
            var active = snapshot?.Networks.FirstOrDefault(n => n.Adapter.Id == snapshot.Active)?.Adapter;
            var items = await Task.Run(() => NetworkTools.InspectQualityOptimizerAsync(active, lastDnsResults, CancellationToken.None));
            optimizerGrid.Rows.Clear();
            foreach (var it in items)
            {
                var idx = optimizerGrid.Rows.Add(it.Title, it.CurrentState, it.Recommendation);
                optimizerGrid.Rows[idx].Height = ThemePalette.Scale(this, 34);
            }
            optimizerStatusLabel.Text = Strings.F("Inspection complete ({0} checks).", items.Length);
        }
        catch (Exception ex) { optimizerStatusLabel.Text = $"Inspection error: {ex.Message}"; }
        finally { inspectOptButton.Enabled = true; }
    }

    private async Task RunHopTraceAsync()
    {
        var target = traceHostInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(target)) return;
        runTraceButton.Enabled = false;
        optimizerStatusLabel.Text = Strings.F("Tracing hops to {0}…", target);
        try
        {
            var hops = await Task.Run(() => NetworkTools.TraceHopsAsync(target, 12, 850, CancellationToken.None));
            traceGrid.Rows.Clear();
            foreach (var h in hops)
            {
                var idx = traceGrid.Rows.Add(h.Hop, h.Role, h.Address, h.RttMs.HasValue ? $"{h.RttMs.Value:0} ms" : "*");
                traceGrid.Rows[idx].Height = ThemePalette.Scale(this, 30);
            }
            optimizerStatusLabel.Text = hops.Length > 0 ? Strings.F("Traced {0} hops to {1}.", hops.Length, target) : Strings.F("Could not resolve or reach {0}.", target);
        }
        catch (Exception ex) { optimizerStatusLabel.Text = $"Hop trace failed: {ex.Message}"; }
        finally { runTraceButton.Enabled = true; }
    }

    private void ExportHtmlReport()
    {
        using var dialog = new SaveFileDialog
        {
            Title = Strings.T("Export NetSwitch Network Quality Report"),
            Filter = "HTML Report (*.html)|*.html",
            FileName = $"NetSwitch-Report-{DateTime.Now:yyyyMMdd-HHmm}.html"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var now = DateTimeOffset.UtcNow;
            var adapters = (snapshot?.Networks ?? []).Select(n => new ReportAdapterRow(
                displayName(n.Adapter),
                n.Adapter.Kind,
                n.Quality?.Status.ToString() ?? (n.Adapter.Up ? "Unknown" : "Offline"),
                n.Quality?.State.Score,
                n.Quality?.Latency,
                n.Quality?.Loss,
                n.Quality?.Mbps,
                uptimeTracker.Summarize(n.Adapter.Id, now).UptimePercent,
                usageStore.TotalBytes(n.Adapter.Id, UsageRange.Days30, now))).ToArray();
            var activeName = snapshot?.Networks.FirstOrDefault(n => n.Adapter.Id == snapshot.Active) is { } act ? displayName(act.Adapter) : "—";
            var ver = typeof(InsightsDialog).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";
            var report = new ReportData(
                now, ver, activeName, settings.Mode.ToString(),
                adapters, lastDnsResults,
                appUsageStore.Query(UsageRange.Days30, null, now),
                [],
                switchEvents.Select(e => new SwitchRecord(e.At, e.Connection, e.Outcome)).ToArray());
            File.WriteAllText(dialog.FileName, HtmlReportBuilder.Build(report), Encoding.UTF8);
            Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Export Report", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void StyleGrid(SmoothGrid g)
    {
        g.BackgroundColor = palette.Surface;
        g.GridColor = palette.Border;
        g.EmptyForeColor = palette.TextMuted;
        g.DefaultCellStyle.BackColor = palette.Surface;
        g.DefaultCellStyle.ForeColor = palette.TextPrimary;
        g.DefaultCellStyle.SelectionBackColor = palette.SelectionBack;
        g.DefaultCellStyle.SelectionForeColor = palette.TextPrimary;
        g.DefaultCellStyle.Padding = new(8, 0, 8, 0);
        g.ColumnHeadersDefaultCellStyle.BackColor = palette.GridHeaderBack;
        g.ColumnHeadersDefaultCellStyle.ForeColor = palette.TextSecondary;
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor = palette.GridHeaderBack;
        g.ColumnHeadersDefaultCellStyle.SelectionForeColor = palette.TextSecondary;
        g.ColumnHeadersDefaultCellStyle.Font = gridHeaderFont;
        g.ColumnHeadersHeight = ThemePalette.Scale(this, 34);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            dialogIcon?.Dispose();
            titleFont.Dispose();
            sectionFont.Dispose();
            descFont.Dispose();
            gridHeaderFont.Dispose();
            boldFont.Dispose();
            badgeFont.Dispose();
        }
        base.Dispose(disposing);
    }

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

    private sealed record FilterChoice(string? Id, string Label) { public override string ToString() => Label; }
    private sealed record AdapterItem(Adapter Adapter, string Label) { public override string ToString() => Label; }
    private sealed record CategoryChoice(string Key, string Label) { public override string ToString() => Label; }
}
