using System.Diagnostics;
using System.Drawing.Drawing2D;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class DownloadManagerDialog : Form
{
    private static readonly Color[] AdapterPalette =
    [
        Color.FromArgb(59, 130, 246),  // Blue
        Color.FromArgb(16, 185, 129),  // Emerald
        Color.FromArgb(139, 92, 246),  // Violet
        Color.FromArgb(245, 158, 11),  // Amber
        Color.FromArgb(6, 182, 212),   // Cyan
        Color.FromArgb(244, 63, 94)    // Rose
    ];

    private readonly MultiWanDownloadManager manager;
    private readonly Func<IReadOnlyList<Adapter>> getAdapters;
    private readonly Func<Adapter, string> displayName;
    private readonly Settings settings;
    private readonly ThemePalette palette;
    private readonly Dictionary<string, Color> adapterColors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> adapterLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RoundedButton> chipButtons = new(StringComparer.Ordinal);
    private string lastChipSignature = "";
    private readonly System.Windows.Forms.Timer uiTimer = new() { Interval = 350 };

    private readonly Icon? dialogIcon;
    private readonly Font titleFont = new("Segoe UI Bold", 15f, FontStyle.Bold);
    private readonly Font sectionFont = new("Segoe UI Semibold", 8.75f);
    private readonly Font boldFont = new("Segoe UI Semibold", 9.25f);
    private readonly Font subFont = new("Segoe UI", 8f);
    private readonly Font badgeFont = new("Segoe UI Semibold", 8f);
    private readonly Font gridHeaderFont = new("Segoe UI Semibold", 8.75f);

    private readonly StatusPill totalSpeedPill = new();
    private readonly RoundedButton slowModeButton = new() { Text = "Slow Mode", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton newDownloadButton = new() { Text = "+ New Download", Variant = ButtonVariant.Primary };

    private readonly FlowLayoutPanel networkChipsFlow = new() { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new(0) };
    private readonly SegmentedBar filterBar = new("All", "Active", "Paused", "Done");
    private readonly ComboBox categoryCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed, Width = 104 };
    private readonly TextBox searchBox = new() { BorderStyle = BorderStyle.None, Dock = DockStyle.Fill };

    private readonly SmoothGrid grid = new() { Dock = DockStyle.Fill };
    private readonly ContextMenuStrip itemMenu = new();

    private readonly RoundedButton pauseResumeButton = new() { Text = "Pause / Resume" };
    private readonly RoundedButton openFolderButton = new() { Text = "Open Folder", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton replaceUrlButton = new() { Text = "Replace URL", Variant = ButtonVariant.Ghost };
    private readonly RoundedButton removeButton = new() { Text = "Remove", Variant = ButtonVariant.Ghost };
    private readonly Label statusLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true };

    internal DownloadManagerDialog(
        MultiWanDownloadManager manager,
        Func<IReadOnlyList<Adapter>> getAdapters,
        Func<Adapter, string> displayName,
        Settings settings,
        bool dark)
    {
        this.manager = manager;
        this.getAdapters = getAdapters;
        this.displayName = displayName;
        this.settings = settings;
        palette = ThemePalette.For(dark);

        Text = "NetSwitch Multi-WAN Download Manager";
        dialogIcon = BrandIcons.LoadAppIcon();
        if (dialogIcon is not null) Icon = dialogIcon;
        Font = new("Segoe UI", 9.25f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        DoubleBuffered = true;
        ThemePalette.FitToScreen(this, 1080, 680, 820, 520);

        AssignAdapterColors();
        Build();
        RefreshNetworkChips();
        RefreshGrid();

        manager.Changed += OnManagerChanged;
        uiTimer.Tick += (_, _) => { RefreshHeaderStats(); RefreshNetworkChips(); RefreshGrid(); };
        uiTimer.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void OnManagerChanged()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (!IsDisposed) { RefreshHeaderStats(); RefreshNetworkChips(); RefreshGrid(); } }); }
        catch { }
    }

    private void AssignAdapterColors()
    {
        adapterColors.Clear();
        adapterLabels.Clear();
        var idx = 0;
        foreach (var a in getAdapters().Where(a => a.Physical))
        {
            adapterColors[a.Id] = AdapterPalette[idx % AdapterPalette.Length];
            adapterLabels[a.Id] = displayName(a);
            idx++;
        }
        adapterColors[MultiWanDownloadManager.SystemAdapterId] = AdapterPalette[4];
        adapterLabels[MultiWanDownloadManager.SystemAdapterId] = "System / Proxy";
    }

    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(18, 14, 18, 12), ColumnCount = 1, RowCount = 5 };
        root.RowStyles.Add(new(SizeType.AutoSize));       // 0: Header
        root.RowStyles.Add(new(SizeType.AutoSize));       // 1: Plexo Multi-WAN Bonding Strip
        root.RowStyles.Add(new(SizeType.AutoSize));       // 2: Filter & Bulk Toolbar
        root.RowStyles.Add(new(SizeType.Percent, 100));   // 3: Downloads Grid
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 40))); // 4: Bottom Strip
        Controls.Add(root);

        // Row 0: Header
        var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new(0, 0, 0, 10) };
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        header.ColumnStyles.Add(new(SizeType.AutoSize));

        var leftHead = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new(0) };
        leftHead.Controls.Add(new Label { Text = "Download Manager", UseMnemonic = false, AutoSize = true, Font = titleFont, ForeColor = palette.TextPrimary, Margin = new(0, 0, 10, 0) });
        totalSpeedPill.Margin = new(0, 4, 0, 0);
        leftHead.Controls.Add(totalSpeedPill);
        header.Controls.Add(leftHead, 0, 0);

        var rightHead = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new(0) };
        newDownloadButton.ApplyTheme(palette);
        newDownloadButton.Margin = new(6, 2, 0, 0);
        newDownloadButton.Click += (_, _) => OpenNewDownloadDialog(null);
        slowModeButton.ApplyTheme(palette);
        slowModeButton.Margin = new(6, 2, 0, 0);
        slowModeButton.Click += (_, _) =>
        {
            manager.SetSlowMode(!manager.SlowMode);
            RefreshHeaderStats();
        };
        rightHead.Controls.AddRange([newDownloadButton, slowModeButton]);
        header.Controls.Add(rightHead, 1, 0);
        root.Controls.Add(header, 0, 0);

        // Row 1: Plexo Multi-WAN Bonding Strip Card
        var bondCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 10, 14, 10), Margin = new(0, 0, 0, 10) };
        bondCard.ApplyTheme(palette);
        var bondLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, BackColor = palette.Surface, Margin = new(0) };
        bondLayout.Controls.Add(new Label
        {
            Text = "MULTI-WAN BONDING (PLEXO ENGINE) — CLICK ANY CONNECTION TO INCLUDE OR EXCLUDE FROM DOWNLOADS",
            UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 6)
        });
        networkChipsFlow.BackColor = palette.Surface;
        bondLayout.Controls.Add(networkChipsFlow);
        bondCard.Controls.Add(bondLayout);
        root.Controls.Add(bondCard, 0, 1);

        // Row 2: Filter & Bulk Toolbar
        var toolRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new(0, 0, 0, 8) };
        toolRow.ColumnStyles.Add(new(SizeType.Percent, 100));
        toolRow.ColumnStyles.Add(new(SizeType.AutoSize));

        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new(0) };
        filterBar.ApplyTheme(palette);
        filterBar.Margin = new(0, 1, 8, 2);
        filterBar.SelectedIndexChanged += (_, _) => RefreshGrid();

        categoryCombo.BackColor = palette.Surface;
        categoryCombo.ForeColor = palette.TextPrimary;
        categoryCombo.ItemHeight = ThemePalette.Scale(this, 22);
        categoryCombo.Margin = new(0, 3, 8, 2);
        categoryCombo.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            var sel = (e.State & DrawItemState.Selected) != 0;
            using var bg = new SolidBrush(sel ? palette.SelectionBack : palette.Surface);
            e.Graphics.FillRectangle(bg, e.Bounds);
            var txt = categoryCombo.Items[e.Index]?.ToString() ?? "";
            TextRenderer.DrawText(e.Graphics, txt, Font, Rectangle.Inflate(e.Bounds, -4, 0), palette.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        };
        foreach (var cat in Enum.GetValues<DownloadCategory>()) categoryCombo.Items.Add(cat);
        categoryCombo.SelectedIndex = 0;
        categoryCombo.SelectedIndexChanged += (_, _) => RefreshGrid();

        var searchWrap = new CardPanel
        {
            Width = ThemePalette.Scale(this, 138),
            Height = ThemePalette.Scale(this, 30),
            Padding = new(8, 6, 8, 4),
            Margin = new(0, 1, 8, 2)
        };
        searchWrap.ApplyTheme(palette);
        searchBox.BackColor = palette.Surface;
        searchBox.ForeColor = palette.TextPrimary;
        searchBox.TextChanged += (_, _) => { searchWrap.Invalidate(); RefreshGrid(); };
        searchBox.GotFocus += (_, _) => searchWrap.Invalidate();
        searchBox.LostFocus += (_, _) => searchWrap.Invalidate();
        searchWrap.Controls.Add(searchBox);
        filters.Controls.AddRange([filterBar, categoryCombo, searchWrap]);
        toolRow.Controls.Add(filters, 0, 0);

        var bulkBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new(0) };
        var clearBtn = new RoundedButton { Text = "Clear Done", Variant = ButtonVariant.Ghost };
        var resumeAllBtn = new RoundedButton { Text = "Resume All", Variant = ButtonVariant.Ghost };
        var pauseAllBtn = new RoundedButton { Text = "Pause All", Variant = ButtonVariant.Ghost };
        var batchBtn = new RoundedButton { Text = "Batch Add", Variant = ButtonVariant.Ghost };
        var pasteBtn = new RoundedButton { Text = "Paste URL", Variant = ButtonVariant.Ghost };
        clearBtn.Click += (_, _) => manager.ClearCompleted();
        resumeAllBtn.Click += (_, _) => manager.ResumeAll();
        pauseAllBtn.Click += (_, _) => manager.PauseAll();
        batchBtn.Click += (_, _) => OpenBatchDialog();
        pasteBtn.Click += (_, _) => PasteAndDownload();
        foreach (var b in new[] { clearBtn, resumeAllBtn, pauseAllBtn, batchBtn, pasteBtn })
        {
            b.ApplyTheme(palette);
            b.Margin = new(4, 1, 0, 2);
            bulkBtns.Controls.Add(b);
        }
        toolRow.Controls.Add(bulkBtns, 1, 0);
        root.Controls.Add(toolRow, 0, 2);

        // Row 3: Downloads Grid Card
        var gridCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(8), Margin = new(0, 0, 0, 6) };
        gridCard.ApplyTheme(palette);
        grid.BackgroundColor = palette.Surface;
        grid.GridColor = palette.Border;
        grid.EmptyForeColor = palette.TextMuted;
        grid.EmptyMessage = "No downloads yet — click '+ New Download' or copy any file link to accelerate across all active connections.";
        grid.DefaultCellStyle.BackColor = palette.Surface;
        grid.DefaultCellStyle.ForeColor = palette.TextPrimary;
        grid.DefaultCellStyle.SelectionBackColor = palette.SelectionBack;
        grid.DefaultCellStyle.SelectionForeColor = palette.TextPrimary;
        grid.ColumnHeadersDefaultCellStyle.BackColor = palette.GridHeaderBack;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = palette.TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = palette.GridHeaderBack;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = palette.TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.Font = gridHeaderFont;
        grid.ColumnHeadersHeight = ThemePalette.Scale(this, 36);
        grid.RowTemplate.Height = ThemePalette.Scale(this, 56);

        foreach (var col in new (string Name, float Weight, DataGridViewContentAlignment Align)[]
        {
            ("File", 220, DataGridViewContentAlignment.MiddleLeft),
            ("Progress (Multi-WAN Chunks)", 230, DataGridViewContentAlignment.MiddleLeft),
            ("Size", 105, DataGridViewContentAlignment.MiddleRight),
            ("Speed & ETA", 115, DataGridViewContentAlignment.MiddleRight),
            ("Networks", 145, DataGridViewContentAlignment.MiddleLeft),
            ("Status", 95, DataGridViewContentAlignment.MiddleCenter)
        })
        {
            var i = grid.Columns.Add(col.Name, col.Name);
            grid.Columns[i].FillWeight = col.Weight;
            grid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns[i].DefaultCellStyle.Alignment = col.Align;
            grid.Columns[i].HeaderCell.Style.Alignment = col.Align;
        }
        grid.CellPainting += PaintDownloadCell;
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenSelectedFile(); };
        grid.SelectionChanged += (_, _) => UpdateSelectionButtons();
        grid.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
            {
                grid.ClearSelection();
                grid.Rows[e.RowIndex].Selected = true;
                grid.CurrentCell = grid.Rows[e.RowIndex].Cells[0];
            }
        };

        itemMenu.Items.Add("Pause / Resume", null, (_, _) => ToggleSelectedPauseResume());
        itemMenu.Items.Add("Retry", null, (_, _) => { if (Selected() is { } it) manager.Resume(it.Id); });
        itemMenu.Items.Add("Replace Expired URL…", null, (_, _) => ReplaceSelectedUrl());
        itemMenu.Items.Add(new ToolStripSeparator());
        itemMenu.Items.Add("Open File", null, (_, _) => OpenSelectedFile());
        itemMenu.Items.Add("Open Containing Folder", null, (_, _) => OpenSelectedFolder());
        itemMenu.Items.Add("Copy Download URL", null, (_, _) => { if (Selected() is { } it) try { Clipboard.SetText(it.Url); } catch { } });
        itemMenu.Items.Add(new ToolStripSeparator());
        itemMenu.Items.Add("Remove from List", null, (_, _) => { if (Selected() is { } it) manager.Remove(it.Id, deleteFile: false); });
        itemMenu.Items.Add("Delete Download & File", null, (_, _) => DeleteSelectedWithFile());
        ThemePalette.StyleMenu(itemMenu, palette);
        grid.ContextMenuStrip = itemMenu;

        gridCard.Controls.Add(grid);
        root.Controls.Add(gridCard, 0, 3);

        // Row 4: Minimal Bottom Strip
        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0) };
        bottom.ColumnStyles.Add(new(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new(SizeType.Percent, 100));

        var leftAct = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new(0) };
        pauseResumeButton.Click += (_, _) => ToggleSelectedPauseResume();
        openFolderButton.Click += (_, _) => OpenSelectedFolder();
        replaceUrlButton.Click += (_, _) => ReplaceSelectedUrl();
        removeButton.Click += (_, _) => { if (Selected() is { } it) manager.Remove(it.Id, deleteFile: false); };
        foreach (var b in new[] { pauseResumeButton, openFolderButton, replaceUrlButton, removeButton })
        {
            b.ApplyTheme(palette);
            b.Margin = new(0, 2, 6, 0);
            leftAct.Controls.Add(b);
        }
        bottom.Controls.Add(leftAct, 0, 0);

        statusLabel.Font = subFont;
        statusLabel.ForeColor = palette.TextSecondary;
        bottom.Controls.Add(statusLabel, 1, 0);
        root.Controls.Add(bottom, 0, 4);

        RefreshHeaderStats();
        UpdateSelectionButtons();
    }

    private void RefreshHeaderStats()
    {
        var agg = manager.TotalAggregateSpeedBytesPerSec();
        var activeCount = manager.Snapshot().Count(i => i.Status is DownloadStatus.Downloading or DownloadStatus.Probing);
        totalSpeedPill.SetState(
            agg > 0 ? $"↓ {TrafficFormat.Rate(agg)} ({activeCount} active)" : activeCount > 0 ? $"Connecting ({activeCount})" : "Idle • 0 B/s",
            agg > 0 ? palette.Success : palette.Accent,
            agg > 0 ? palette.SuccessSoft : palette.AccentSoft,
            pulse: agg > 0);

        slowModeButton.Text = manager.SlowMode ? "Slow Mode ✓" : "Slow Mode";
        slowModeButton.Variant = manager.SlowMode ? ButtonVariant.Default : ButtonVariant.Ghost;
        statusLabel.Text = manager.SlowMode
            ? "Slow Mode active (1.5 MB/s cap for smooth gaming & calls)."
            : $"Default folder: {(string.IsNullOrWhiteSpace(settings.DownloadFolder) ? Preferences.DefaultDownloadFolder : settings.DownloadFolder)}";
    }

    private void RefreshNetworkChips()
    {
        var speeds = manager.LiveSpeedByAdapter();
        var adapters = getAdapters().Where(a => a.Physical && a.Eligible).ToArray();
        var sig = string.Join("|", adapters.Select(a => a.Id));

        if (sig != lastChipSignature)
        {
            lastChipSignature = sig;
            AssignAdapterColors();
            networkChipsFlow.Controls.Clear();
            chipButtons.Clear();

            foreach (var a in adapters)
            {
                var id = a.Id;
                var chip = new RoundedButton { Margin = new(0, 0, 8, 4) };
                chip.ApplyTheme(palette);
                chip.Click += (_, _) =>
                {
                    manager.SetAdapterEnabled(id, !manager.IsAdapterEnabled(id));
                    RefreshNetworkChips();
                };
                chipButtons[id] = chip;
                networkChipsFlow.Controls.Add(chip);
            }

            if (adapters.Length == 0)
            {
                networkChipsFlow.Controls.Add(new Label
                {
                    Text = "Using System / Proxy route (connect 2+ physical networks like Ethernet + Wi-Fi or USB Hotspot to combine speeds).",
                    AutoSize = true, Font = subFont, ForeColor = palette.TextSecondary, Margin = new(0, 4, 0, 4)
                });
            }
        }

        foreach (var a in adapters)
        {
            if (!chipButtons.TryGetValue(a.Id, out var chip)) continue;
            var enabled = manager.IsAdapterEnabled(a.Id);
            var col = adapterColors.GetValueOrDefault(a.Id, palette.Accent);
            var spd = speeds.GetValueOrDefault(a.Id);
            var nextText = spd > 0 ? $"● {displayName(a)} • {TrafficFormat.Rate(spd)}" : $"{(enabled ? "●" : "○")} {displayName(a)}";
            if (chip.Text != nextText) chip.Text = nextText;
            chip.Variant = enabled ? ButtonVariant.Default : ButtonVariant.Ghost;
            chip.ForeColor = enabled ? col : palette.TextMuted;
        }
    }

    private void RefreshGrid()
    {
        var selectedId = Selected()?.Id;
        var all = manager.Snapshot();
        var filterIdx = filterBar.SelectedIndex;
        var cat = categoryCombo.SelectedItem is DownloadCategory c ? c : DownloadCategory.All;
        var q = searchBox.Text.Trim();

        var filtered = all.Where(item =>
        {
            if (filterIdx == 1 && item.Status is not (DownloadStatus.Downloading or DownloadStatus.Probing or DownloadStatus.Queued)) return false;
            if (filterIdx == 2 && item.Status is not (DownloadStatus.Paused or DownloadStatus.Failed)) return false;
            if (filterIdx == 3 && item.Status != DownloadStatus.Completed) return false;
            if (cat != DownloadCategory.All && item.Category != cat) return false;
            if (q.Length > 0 && !item.FileName.Contains(q, StringComparison.OrdinalIgnoreCase) && !item.Url.Contains(q, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }).ToArray();

        grid.SuspendLayout();
        var sameOrder = grid.RowCount == filtered.Length &&
            Enumerable.Range(0, grid.RowCount).All(i => (grid.Rows[i].Tag as DownloadItem)?.Id == filtered[i].Id);
        if (!sameOrder)
        {
            grid.Rows.Clear();
            var h = ThemePalette.Scale(this, 56);
            foreach (var item in filtered)
            {
                var idx = grid.Rows.Add();
                grid.Rows[idx].Height = h;
                grid.Rows[idx].Tag = item;
                if (item.Id == selectedId) grid.Rows[idx].Selected = true;
            }
        }
        else
        {
            for (var i = 0; i < filtered.Length; i++) grid.Rows[i].Tag = filtered[i];
        }
        grid.ResumeLayout();
        grid.Invalidate();
        UpdateSelectionButtons();
    }

    private void PaintDownloadCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= grid.RowCount || grid.Rows[e.RowIndex].Tag is not DownloadItem item) return;
        var selected = (e.State & DataGridViewElementStates.Selected) != 0;
        var hovered = !selected && e.RowIndex == grid.HoveredRowIndex;
        if (hovered)
        {
            using var b = new SolidBrush(palette.SurfaceHover);
            e.Graphics!.FillRectangle(b, e.CellBounds);
            using var pen = new Pen(palette.Border);
            e.Graphics.DrawLine(pen, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);
        }
        else e.PaintBackground(e.ClipBounds, selected);

        var g = e.Graphics!;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pad = ThemePalette.Scale(this, 8);

        if (e.ColumnIndex == 0)
        {
            var topH = Math.Max(18, (int)(e.CellBounds.Height * 0.52));
            var botH = Math.Max(14, e.CellBounds.Height - topH - 4);
            var textRect = new Rectangle(e.CellBounds.X + pad, e.CellBounds.Y + 4, Math.Max(30, e.CellBounds.Width - pad * 2), topH);
            var subRect = new Rectangle(e.CellBounds.X + pad, e.CellBounds.Y + topH, Math.Max(30, e.CellBounds.Width - pad * 2), botH);
            TextRenderer.DrawText(g, item.FileName, boldFont, textRect, palette.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var sub = !string.IsNullOrWhiteSpace(item.Error) ? item.Error : $"{item.Category}  •  {item.Folder}";
            TextRenderer.DrawText(g, sub, subFont, subRect, !string.IsNullOrWhiteSpace(item.Error) ? palette.Danger : palette.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.Handled = true;
            return;
        }

        if (e.ColumnIndex == 1)
        {
            // Plexo-style color-coded multi-network segmented block map + % label
            var pctText = $"{item.ProgressPercent:0.#}%";
            var pctW = ThemePalette.Scale(this, 44);
            var mapW = Math.Max(40, e.CellBounds.Width - pad * 2 - pctW - 6);
            var mapH = ThemePalette.Scale(this, 10);
            var mapY = e.CellBounds.Y + (e.CellBounds.Height - mapH) / 2;
            var mapRect = new Rectangle(e.CellBounds.X + pad, mapY, mapW, mapH);

            using (var track = UiDraw.RoundedRect(mapRect, mapH / 2))
            using (var tb = new SolidBrush(palette.SurfaceAlt))
                g.FillPath(tb, track);

            var blocks = item.Blocks;
            if (blocks.Length > 0)
            {
                var slots = Math.Min(blocks.Length, 32);
                var segGap = 1.5f;
                var segW = Math.Max(2f, (mapW - segGap * (slots - 1)) / slots);
                for (var s = 0; s < slots; s++)
                {
                    var bIdx = Math.Min(blocks.Length - 1, (int)((long)s * blocks.Length / slots));
                    var blk = blocks[bIdx];
                    var color = blk.Status == BlockStatus.Completed
                        ? adapterColors.GetValueOrDefault(blk.OwnerAdapterId ?? "", palette.Success)
                        : blk.Status == BlockStatus.Downloading
                            ? Color.FromArgb(170, adapterColors.GetValueOrDefault(blk.OwnerAdapterId ?? "", palette.AccentLight))
                            : palette.Border;
                    var sx = mapRect.X + (int)Math.Round(s * (segW + segGap));
                    var sw = Math.Max(2, (int)Math.Floor(segW));
                    using var sp = UiDraw.RoundedRect(new Rectangle(sx, mapRect.Y, sw, mapH), Math.Min(3, sw / 2));
                    using var sb = new SolidBrush(color);
                    g.FillPath(sb, sp);
                }
            }
            else if (item.ProgressPercent > 0)
            {
                var fw = Math.Max(mapH, (int)Math.Round(mapW * item.ProgressPercent / 100.0));
                using var fp = UiDraw.RoundedRect(new Rectangle(mapRect.X, mapRect.Y, Math.Min(mapW, fw), mapH), mapH / 2);
                using var fb = new SolidBrush(item.Status == DownloadStatus.Completed ? palette.Success : palette.Accent);
                g.FillPath(fb, fp);
            }

            TextRenderer.DrawText(g, pctText, boldFont,
                new Rectangle(mapRect.Right + 6, e.CellBounds.Y, pctW, e.CellBounds.Height),
                palette.TextPrimary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            e.Handled = true;
            return;
        }

        if (e.ColumnIndex == 2)
        {
            var sizeStr = item.TotalBytes > 0
                ? $"{TrafficFormat.Volume(item.DownloadedBytes)} / {TrafficFormat.Volume(item.TotalBytes)}"
                : TrafficFormat.Volume(item.DownloadedBytes);
            TextRenderer.DrawText(g, sizeStr, subFont, Rectangle.Inflate(e.CellBounds, -pad, 0), palette.TextSecondary,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.Handled = true;
            return;
        }

        if (e.ColumnIndex == 3)
        {
            var topH = Math.Max(18, (int)(e.CellBounds.Height * 0.50));
            var botH = Math.Max(14, e.CellBounds.Height - topH - 4);
            var spdText = item.Status == DownloadStatus.Downloading ? $"↓ {TrafficFormat.Rate(item.AggregateSpeedBytesPerSec)}" : "—";
            var etaText = item.EtaSeconds is { } eta and > 0 ? $"ETA {FormatEta(eta)}" : item.Status == DownloadStatus.Completed ? "Done" : "—";
            TextRenderer.DrawText(g, spdText, boldFont, new Rectangle(e.CellBounds.X + pad, e.CellBounds.Y + 4, e.CellBounds.Width - pad * 2, topH),
                item.Status == DownloadStatus.Downloading ? palette.AccentLight : palette.TextMuted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, etaText, subFont, new Rectangle(e.CellBounds.X + pad, e.CellBounds.Y + topH, e.CellBounds.Width - pad * 2, botH),
                palette.TextSecondary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            e.Handled = true;
            return;
        }

        if (e.ColumnIndex == 4)
        {
            string netText;
            if (item.Status == DownloadStatus.Downloading && item.SpeedByAdapter.Count > 0)
                netText = string.Join(" + ", item.SpeedByAdapter.OrderByDescending(p => p.Value).Take(2)
                    .Select(p => $"{adapterLabels.GetValueOrDefault(p.Key, "Net")} {TrafficFormat.Rate(p.Value)}"));
            else if (item.BytesByAdapter.Count > 0)
                netText = string.Join(", ", item.BytesByAdapter.OrderByDescending(p => p.Value).Take(2)
                    .Select(p => $"{adapterLabels.GetValueOrDefault(p.Key, "Net")} ({TrafficFormat.Volume(p.Value)})"));
            else
                netText = $"{Math.Max(1, item.SelectedAdapterIds.Length)} network(s)";
            TextRenderer.DrawText(g, netText, subFont, Rectangle.Inflate(e.CellBounds, -pad, 0), palette.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.Handled = true;
            return;
        }

        if (e.ColumnIndex == 5)
        {
            var (fill, fg) = item.Status switch
            {
                DownloadStatus.Downloading => (palette.AccentSoft, palette.AccentLight),
                DownloadStatus.Completed => (palette.SuccessSoft, palette.Success),
                DownloadStatus.Paused or DownloadStatus.Queued => (palette.WarningSoft, palette.Warning),
                DownloadStatus.Failed or DownloadStatus.Cancelled => (palette.DangerSoft, palette.Danger),
                _ => (palette.SurfaceAlt, palette.TextSecondary)
            };
            UiDraw.DrawBadge(g, e.CellBounds, item.Status.ToString(), badgeFont, fill, fg);
            e.Handled = true;
        }
    }

    private DownloadItem? Selected() => grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as DownloadItem : null;

    private void UpdateSelectionButtons()
    {
        var sel = Selected();
        var has = sel is not null;
        pauseResumeButton.Enabled = has && sel!.Status != DownloadStatus.Completed;
        pauseResumeButton.Text = sel?.Status is DownloadStatus.Downloading or DownloadStatus.Probing ? "Pause" : "Resume";
        openFolderButton.Enabled = has;
        replaceUrlButton.Enabled = has && sel!.Status != DownloadStatus.Completed;
        removeButton.Enabled = has;
    }

    private void ToggleSelectedPauseResume()
    {
        if (Selected() is not { } sel) return;
        if (sel.Status is DownloadStatus.Downloading or DownloadStatus.Probing or DownloadStatus.Queued)
            manager.Pause(sel.Id);
        else
            manager.Resume(sel.Id);
    }

    private void OpenSelectedFile()
    {
        if (Selected() is not { } sel || !File.Exists(sel.DestinationPath)) return;
        try { Process.Start(new ProcessStartInfo(sel.DestinationPath) { UseShellExecute = true })?.Dispose(); } catch { }
    }

    private void OpenSelectedFolder()
    {
        if (Selected() is not { } sel) return;
        try
        {
            if (File.Exists(sel.DestinationPath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{sel.DestinationPath}\"") { UseShellExecute = true })?.Dispose();
            else if (Directory.Exists(sel.Folder))
                Process.Start(new ProcessStartInfo(sel.Folder) { UseShellExecute = true })?.Dispose();
        }
        catch { }
    }

    private void ReplaceSelectedUrl()
    {
        if (Selected() is not { } sel) return;
        using var dlg = new Form
        {
            Text = "Replace Expired Download URL", FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, Font = Font, BackColor = palette.Canvas, ForeColor = palette.TextPrimary
        };
        ThemePalette.FitToScreen(dlg, 520, 140, 420, 130);
        dlg.HandleCreated += (_, _) => ThemePalette.ApplyTitleBar(dlg, palette.Dark);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(14), ColumnCount = 1, RowCount = 2 };
        panel.RowStyles.Add(new(SizeType.Percent, 100));
        panel.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(dlg, 40)));
        var input = new TextBox { Dock = DockStyle.Top, Text = sel.Url, BackColor = palette.SurfaceAlt, ForeColor = palette.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
        var btns = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 6, 0, 0) };
        var cancel = new RoundedButton { Text = "Cancel", DialogResult = DialogResult.Cancel }; cancel.ApplyTheme(palette); cancel.Margin = new(8, 0, 0, 0);
        var ok = new RoundedButton { Text = "Update & Resume", DialogResult = DialogResult.OK, Variant = ButtonVariant.Primary }; ok.ApplyTheme(palette);
        btns.Controls.AddRange([cancel, ok]);
        panel.Controls.Add(input);
        panel.Controls.Add(btns);
        dlg.Controls.Add(panel);
        dlg.AcceptButton = ok; dlg.CancelButton = cancel;
        if (dlg.ShowDialog(this) == DialogResult.OK && Uri.TryCreate(input.Text.Trim(), UriKind.Absolute, out _))
        {
            manager.ReplaceUrl(sel.Id, input.Text.Trim());
            manager.Resume(sel.Id);
        }
    }

    private void DeleteSelectedWithFile()
    {
        if (Selected() is not { } sel) return;
        if (MessageBox.Show(this, $"Delete '{sel.FileName}' and its downloaded file from disk?", "Delete Download", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            manager.Remove(sel.Id, deleteFile: true);
    }

    private void PasteAndDownload()
    {
        try
        {
            var text = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
            OpenNewDownloadDialog(Uri.TryCreate(text, UriKind.Absolute, out _) ? text : null);
        }
        catch { OpenNewDownloadDialog(null); }
    }

    internal void OpenNewDownloadDialog(string? initialUrl)
    {
        using var dlg = new NewDownloadDialog(getAdapters(), displayName, settings, palette, initialUrl);
        if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.ResultUrl))
        {
            manager.Enqueue(
                dlg.ResultUrl,
                dlg.ResultFolder,
                dlg.ResultFileName,
                dlg.SelectedAdapterIds,
                dlg.StreamsPerAdapter,
                dlg.SpeedLimitMbPerSec,
                startImmediately: true);
            RefreshGrid();
        }
    }

    private void OpenBatchDialog()
    {
        using var dlg = new Form
        {
            Text = "Batch Add Downloads", FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, Font = Font, BackColor = palette.Canvas, ForeColor = palette.TextPrimary
        };
        ThemePalette.FitToScreen(dlg, 560, 320, 460, 260);
        dlg.HandleCreated += (_, _) => ThemePalette.ApplyTitleBar(dlg, palette.Dark);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(14), ColumnCount = 1, RowCount = 3 };
        panel.RowStyles.Add(new(SizeType.AutoSize));
        panel.RowStyles.Add(new(SizeType.Percent, 100));
        panel.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(dlg, 42)));
        panel.Controls.Add(new Label { Text = "Paste one download URL per line (all active Multi-WAN networks will be combined):", AutoSize = true, ForeColor = palette.TextSecondary, Margin = new(0, 0, 0, 8) });
        var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, BackColor = palette.SurfaceAlt, ForeColor = palette.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
        var btns = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 8, 0, 0) };
        var cancel = new RoundedButton { Text = "Cancel", DialogResult = DialogResult.Cancel }; cancel.ApplyTheme(palette); cancel.Margin = new(8, 0, 0, 0);
        var ok = new RoundedButton { Text = "Queue All", DialogResult = DialogResult.OK, Variant = ButtonVariant.Primary }; ok.ApplyTheme(palette);
        btns.Controls.AddRange([cancel, ok]);
        panel.Controls.Add(box);
        panel.Controls.Add(btns);
        dlg.Controls.Add(panel);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            foreach (var line in box.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Uri.TryCreate(line, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
                    manager.Enqueue(line, null, null, null);
            }
            RefreshGrid();
        }
    }

    private static string FormatEta(double seconds)
    {
        if (seconds < 60) return $"{seconds:0}s";
        if (seconds < 3600) return $"{(int)(seconds / 60)}m {(int)(seconds % 60)}s";
        return $"{(int)(seconds / 3600)}h {(int)((seconds % 3600) / 60)}m";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            manager.Changed -= OnManagerChanged;
            uiTimer.Dispose();
            itemMenu.Dispose();
            dialogIcon?.Dispose();
            titleFont.Dispose();
            sectionFont.Dispose();
            boldFont.Dispose();
            subFont.Dispose();
            badgeFont.Dispose();
            gridHeaderFont.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class NewDownloadDialog : Form
{
    private readonly ThemePalette palette;
    private readonly IReadOnlyList<Adapter> adapters;
    private readonly Func<Adapter, string> displayName;
    private readonly Icon? dialogIcon;

    private readonly TextBox urlBox = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox fileNameBox = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox folderBox = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly Label probeLabel = new() { AutoSize = true };
    private readonly FlowLayoutPanel netStack = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
    private readonly List<(string Id, ToggleSwitch Switch)> netToggles = [];
    private readonly FluentStepper streamsStepper = new() { Minimum = 1, Maximum = 16, Increment = 1, UnitSuffix = "streams" };
    private readonly FluentStepper limitStepper = new() { Minimum = 0, Maximum = 500, Increment = 0.5m, DecimalPlaces = 1, UnitSuffix = "MB/s" };

    internal string ResultUrl => urlBox.Text.Trim();
    internal string ResultFileName => fileNameBox.Text.Trim();
    internal string ResultFolder => folderBox.Text.Trim();
    internal int StreamsPerAdapter => (int)streamsStepper.Value;
    internal double SpeedLimitMbPerSec => (double)limitStepper.Value;
    internal string[] SelectedAdapterIds
    {
        get
        {
            var picked = netToggles.Where(t => t.Switch.Checked).Select(t => t.Id).ToArray();
            return picked.Length > 0 ? picked : [MultiWanDownloadManager.SystemAdapterId];
        }
    }

    internal NewDownloadDialog(
        IReadOnlyList<Adapter> adapters,
        Func<Adapter, string> displayName,
        Settings settings,
        ThemePalette palette,
        string? initialUrl)
    {
        this.adapters = adapters;
        this.displayName = displayName;
        this.palette = palette;

        Text = "New Multi-WAN Download";
        dialogIcon = BrandIcons.LoadAppIcon();
        if (dialogIcon is not null) Icon = dialogIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Font = new("Segoe UI", 9.25f);
        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        ThemePalette.FitToScreen(this, 600, 470, 520, 420);

        urlBox.Text = initialUrl ?? "";
        fileNameBox.Text = string.IsNullOrWhiteSpace(initialUrl) ? "" : DownloadFileNaming.SanitizeFileName(null, initialUrl);
        folderBox.Text = string.IsNullOrWhiteSpace(settings.DownloadFolder) ? Preferences.DefaultDownloadFolder : settings.DownloadFolder;
        streamsStepper.Value = Math.Clamp(settings.DownloadStreamsPerAdapter, 1, 16);
        limitStepper.Value = Math.Clamp((decimal)settings.DownloadSpeedLimitMbPerSec, 0, 500);

        Build();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 1, RowCount = 6 };
        root.RowStyles.Add(new(SizeType.AutoSize)); // URL
        root.RowStyles.Add(new(SizeType.AutoSize)); // File & Folder
        root.RowStyles.Add(new(SizeType.AutoSize)); // Probe info
        root.RowStyles.Add(new(SizeType.Percent, 100)); // Networks list
        root.RowStyles.Add(new(SizeType.AutoSize)); // Steppers
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 44))); // Buttons
        Controls.Add(root);

        // URL row
        var urlRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, Margin = new(0, 0, 0, 8) };
        urlRow.ColumnStyles.Add(new(SizeType.Percent, 100));
        urlRow.ColumnStyles.Add(new(SizeType.AutoSize));
        urlRow.Controls.Add(new Label { Text = "Download URL:", AutoSize = true, ForeColor = palette.TextSecondary }, 0, 0);
        urlBox.BackColor = palette.SurfaceAlt; urlBox.ForeColor = palette.TextPrimary;
        var inspectBtn = new RoundedButton { Text = "Inspect URL", Variant = ButtonVariant.Default, Margin = new(8, 0, 0, 0) };
        inspectBtn.ApplyTheme(palette);
        inspectBtn.Click += async (_, _) => await InspectUrlAsync(inspectBtn);
        urlRow.Controls.Add(urlBox, 0, 1);
        urlRow.Controls.Add(inspectBtn, 1, 1);
        root.Controls.Add(urlRow, 0, 0);

        // File & Folder
        var fileGrid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 2, Margin = new(0, 0, 0, 6) };
        fileGrid.ColumnStyles.Add(new(SizeType.Percent, 45));
        fileGrid.ColumnStyles.Add(new(SizeType.Percent, 55));
        fileGrid.ColumnStyles.Add(new(SizeType.AutoSize));
        fileGrid.Controls.Add(new Label { Text = "File Name:", AutoSize = true, ForeColor = palette.TextSecondary }, 0, 0);
        fileGrid.Controls.Add(new Label { Text = "Save To Folder:", AutoSize = true, ForeColor = palette.TextSecondary }, 1, 0);
        fileNameBox.BackColor = palette.SurfaceAlt; fileNameBox.ForeColor = palette.TextPrimary; fileNameBox.Margin = new(0, 2, 8, 0);
        folderBox.BackColor = palette.SurfaceAlt; folderBox.ForeColor = palette.TextPrimary; folderBox.Margin = new(0, 2, 8, 0);
        var browseBtn = new RoundedButton { Text = "Browse…", Variant = ButtonVariant.Ghost, Margin = new(0, 0, 0, 0) };
        browseBtn.ApplyTheme(palette);
        browseBtn.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { SelectedPath = folderBox.Text };
            if (fbd.ShowDialog(this) == DialogResult.OK) folderBox.Text = fbd.SelectedPath;
        };
        fileGrid.Controls.Add(fileNameBox, 0, 1);
        fileGrid.Controls.Add(folderBox, 1, 1);
        fileGrid.Controls.Add(browseBtn, 2, 1);
        root.Controls.Add(fileGrid, 0, 1);

        probeLabel.ForeColor = palette.AccentLight;
        probeLabel.Text = "Select multiple connections below to combine their bandwidth simultaneously.";
        probeLabel.Margin = new(0, 2, 0, 8);
        root.Controls.Add(probeLabel, 0, 2);

        // Network Bonding ToggleSwitches (crisp Dark & Light Fluent styling)
        var netCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(12, 10, 12, 10), Margin = new(0, 0, 0, 10) };
        netCard.ApplyTheme(palette);
        netStack.BackColor = palette.Surface;
        void AddNetToggle(string id, string label, bool checkedDefault)
        {
            var sw = new ToggleSwitch { Text = label, Checked = checkedDefault, Width = ThemePalette.Scale(this, 500), Margin = new(0, 2, 0, 6) };
            sw.ApplyTheme(palette);
            netToggles.Add((id, sw));
            netStack.Controls.Add(sw);
        }
        foreach (var a in adapters.Where(a => a.Physical && a.Eligible))
            AddNetToggle(a.Id, $"{displayName(a)}  ({a.Kind})", true);
        AddNetToggle(MultiWanDownloadManager.SystemAdapterId, "System / Proxy Route (default Windows egress)", netToggles.Count == 0);
        netCard.Controls.Add(netStack);
        root.Controls.Add(netCard, 0, 3);

        // Steppers row
        var stepRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, RowCount = 1, Margin = new(0, 0, 0, 10) };
        stepRow.ColumnStyles.Add(new(SizeType.AutoSize));
        stepRow.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 148)));
        stepRow.ColumnStyles.Add(new(SizeType.AutoSize));
        stepRow.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 148)));
        streamsStepper.ApplyTheme(palette);
        limitStepper.ApplyTheme(palette);
        stepRow.Controls.Add(new Label { Text = "Streams / Net:", AutoSize = true, ForeColor = palette.TextSecondary, Margin = new(0, 7, 8, 0) }, 0, 0);
        stepRow.Controls.Add(streamsStepper, 1, 0);
        stepRow.Controls.Add(new Label { Text = "Speed Limit (0=∞):", AutoSize = true, ForeColor = palette.TextSecondary, Margin = new(14, 7, 8, 0) }, 2, 0);
        stepRow.Controls.Add(limitStepper, 3, 0);
        root.Controls.Add(stepRow, 0, 4);

        // Buttons
        var btns = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 6, 0, 0) };
        var cancel = new RoundedButton { Text = "Cancel", DialogResult = DialogResult.Cancel }; cancel.ApplyTheme(palette); cancel.Margin = new(8, 0, 0, 0);
        var start = new RoundedButton { Text = "Start Bonded Download", Variant = ButtonVariant.Primary }; start.ApplyTheme(palette);
        start.Click += (_, _) =>
        {
            if (!Uri.TryCreate(urlBox.Text.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            {
                probeLabel.ForeColor = palette.Danger;
                probeLabel.Text = "Enter a valid http:// or https:// download URL.";
                return;
            }
            DialogResult = DialogResult.OK;
        };
        btns.Controls.AddRange([cancel, start]);
        AcceptButton = start;
        CancelButton = cancel;
        root.Controls.Add(btns, 0, 5);
    }

    private async Task InspectUrlAsync(RoundedButton btn)
    {
        var url = urlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out _)) { probeLabel.Text = "Invalid URL."; return; }
        btn.Enabled = false;
        probeLabel.ForeColor = palette.TextSecondary;
        probeLabel.Text = "Probing server headers & Range support…";
        try
        {
            var info = await Task.Run(() => MultiWanDownloadManager.ProbeAsync(url, null, CancellationToken.None));
            fileNameBox.Text = info.FileName;
            probeLabel.ForeColor = info.Splittable ? palette.Success : palette.Warning;
            probeLabel.Text = info.Splittable
                ? $"✓ Ready for Multi-WAN acceleration • Size: {TrafficFormat.Volume(info.TotalBytes)} • Range supported"
                : $"Single-stream server • Size: {(info.TotalBytes > 0 ? TrafficFormat.Volume(info.TotalBytes) : "Unknown")}";
        }
        catch (Exception ex) { probeLabel.ForeColor = palette.Danger; probeLabel.Text = $"Probe failed: {ex.Message}"; }
        finally { btn.Enabled = true; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) dialogIcon?.Dispose();
        base.Dispose(disposing);
    }
}
