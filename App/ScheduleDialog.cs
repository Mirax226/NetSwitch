using NetSwitch.Core;

namespace NetSwitch;

internal sealed record KnownConnectionItem(string Id, string DisplayName, string SystemName, string Kind);

internal sealed class ScheduleDialog : Form
{
    private readonly ThemePalette palette;
    private readonly IReadOnlyList<KnownConnectionItem> connections;
    private readonly List<ScheduleRule> rules;
    private readonly Icon? dialogIcon;

    private readonly ToggleSwitch enabledSwitch = new();
    private readonly SmoothGrid grid = new() { Dock = DockStyle.Fill };
    private readonly RoundedButton editBtn = new() { Text = Strings.T("Edit"), Variant = ButtonVariant.Ghost };
    private readonly RoundedButton toggleBtn = new() { Text = Strings.T("Enable / Disable"), Variant = ButtonVariant.Ghost };
    private readonly RoundedButton deleteBtn = new() { Text = Strings.T("Delete"), Variant = ButtonVariant.Danger };

    private readonly Font titleFont = new("Segoe UI Bold", 14.5f, FontStyle.Bold);
    private readonly Font descFont = new("Segoe UI", 8.25f);
    private readonly Font headerFont = new("Segoe UI Semibold", 8.75f);
    private readonly Font badgeFont = new("Segoe UI Semibold", 8f);

    internal bool ResultEnabled => enabledSwitch.Checked;
    internal List<ScheduleRule> ResultRules => rules.Select(r => r with { DaysOfWeek = [.. r.DaysOfWeek] }).ToList();

    internal ScheduleDialog(
        bool schedulesEnabled,
        IReadOnlyList<ScheduleRule> initialRules,
        IReadOnlyList<KnownConnectionItem> connections,
        bool dark)
    {
        this.connections = connections;
        rules = initialRules.Select(r => r with { DaysOfWeek = [.. (r.DaysOfWeek ?? [])] }).ToList();
        palette = ThemePalette.For(dark);

        Text = Strings.T("Scheduled Internet Switching");
        dialogIcon = BrandIcons.LoadAppIcon();
        if (dialogIcon is not null) Icon = dialogIcon;
        Font = new("Segoe UI", 9.25f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        DoubleBuffered = true;
        ThemePalette.FitToScreen(this, 820, 560, 660, 440);

        enabledSwitch.Checked = schedulesEnabled;
        enabledSwitch.Text = Strings.T("Enable Scheduled Internet Switching");

        Build();
        RefreshGrid();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16, 14, 16, 14), ColumnCount = 1, RowCount = 5 };
        root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 44)));
        Controls.Add(root);

        // Header
        var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, Margin = new(0, 0, 0, 8) };
        header.Controls.Add(new Label { Text = Strings.T("Scheduled Internet Switching"), AutoSize = true, Font = titleFont, ForeColor = palette.TextPrimary, Margin = new(0) });
        header.Controls.Add(new Label { Text = Strings.T("Automatically switch to a specific internet connection at chosen hours (e.g. 02:00 AM nightly package)."), AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 2, 0, 0) });
        root.Controls.Add(header, 0, 0);

        // Master switch card
        var masterCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(12, 8, 12, 8), Margin = new(0, 0, 0, 8) };
        masterCard.ApplyTheme(palette);
        enabledSwitch.ApplyTheme(palette);
        enabledSwitch.Dock = DockStyle.Top;
        masterCard.Controls.Add(enabledSwitch);
        root.Controls.Add(masterCard, 0, 1);

        // Toolbar
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Margin = new(0, 0, 0, 8) };
        var addBtn = new RoundedButton { Text = Strings.T("+ Add Schedule"), Variant = ButtonVariant.Primary };
        var nightlyBtn = new RoundedButton { Text = Strings.T("+ Nightly (02:00–07:00)"), Variant = ButtonVariant.Default };
        addBtn.Click += (_, _) => AddRule(nightlyPreset: false);
        nightlyBtn.Click += (_, _) => AddRule(nightlyPreset: true);
        editBtn.Click += (_, _) => EditSelected();
        toggleBtn.Click += (_, _) => ToggleSelected();
        deleteBtn.Click += (_, _) => DeleteSelected();

        foreach (var b in new[] { addBtn, nightlyBtn, editBtn, toggleBtn, deleteBtn })
        {
            b.ApplyTheme(palette);
            b.Margin = new(0, 2, 6, 2);
            bar.Controls.Add(b);
        }
        root.Controls.Add(bar, 0, 2);

        // Grid
        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new(8), Margin = new(0, 0, 0, 8) };
        card.ApplyTheme(palette);
        grid.BackgroundColor = palette.Surface;
        grid.GridColor = palette.Border;
        grid.EmptyForeColor = palette.TextMuted;
        grid.EmptyMessage = Strings.T("No schedules yet — click '+ Add Schedule' or '+ Nightly (02:00–07:00)' to switch internet automatically by time.");
        grid.DefaultCellStyle.BackColor = palette.Surface;
        grid.DefaultCellStyle.ForeColor = palette.TextPrimary;
        grid.DefaultCellStyle.SelectionBackColor = palette.SelectionBack;
        grid.DefaultCellStyle.SelectionForeColor = palette.TextPrimary;
        grid.ColumnHeadersDefaultCellStyle.BackColor = palette.GridHeaderBack;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = palette.TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = palette.GridHeaderBack;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = palette.TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.Font = headerFont;
        grid.ColumnHeadersHeight = ThemePalette.Scale(this, 34);
        grid.RowTemplate.Height = ThemePalette.Scale(this, 40);

        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "State", HeaderText = Strings.T("Status"), FillWeight = 15, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Strings.T("Rule Name"), FillWeight = 22, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Time", HeaderText = Strings.T("Schedule Time"), FillWeight = 18, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Days", HeaderText = Strings.T("Days"), FillWeight = 17, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Target", HeaderText = Strings.T("Target Network"), FillWeight = 18, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Fallback", HeaderText = Strings.T("Fallback"), FillWeight = 10, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.CellPainting += PaintStateCell;
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditSelected(); };
        grid.SelectionChanged += (_, _) => UpdateButtons();
        card.Controls.Add(grid);
        root.Controls.Add(card, 0, 3);

        // Footer
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 6, 0, 0), Margin = new(0) };
        var cancel = new RoundedButton { Text = Strings.T("Cancel"), DialogResult = DialogResult.Cancel };
        cancel.ApplyTheme(palette);
        cancel.Margin = new(8, 0, 0, 0);
        var save = new RoundedButton { Text = Strings.T("Save"), DialogResult = DialogResult.OK, Variant = ButtonVariant.Primary };
        save.ApplyTheme(palette);
        footer.Controls.AddRange([cancel, save]);
        AcceptButton = save;
        CancelButton = cancel;
        root.Controls.Add(footer, 0, 4);
    }

    private void RefreshGrid()
    {
        var now = DateTimeOffset.Now;
        grid.Rows.Clear();
        foreach (var rule in rules)
        {
            var activeNow = enabledSwitch.Checked && ScheduleEvaluator.IsInWindow(rule, now);
            var stateKey = !rule.Enabled ? "Disabled" : activeNow ? "Active Now" : "Enabled";
            var timeText = string.IsNullOrWhiteSpace(rule.EndTime)
                ? Strings.F("At {0}", rule.StartTime)
                : $"{rule.StartTime} → {rule.EndTime}";
            var targetLabel = connections.FirstOrDefault(c => c.Id == rule.AdapterId)?.DisplayName
                ?? (string.IsNullOrWhiteSpace(rule.AdapterLabel) ? rule.AdapterId : rule.AdapterLabel);
            var idx = grid.Rows.Add(
                stateKey,
                rule.Name,
                timeText,
                ScheduleEvaluator.FormatDays(rule.DaysOfWeek),
                targetLabel,
                Strings.T(rule.FallbackIfOffline ? "Yes" : "No"));
            grid.Rows[idx].Tag = (rule, stateKey);
            grid.Rows[idx].Height = ThemePalette.Scale(this, 40);
        }
        UpdateButtons();
    }

    private void PaintStateCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != 0 || grid.Rows[e.RowIndex].Tag is not ValueTuple<ScheduleRule, string> tag) return;
        e.PaintBackground(e.ClipBounds, (e.State & DataGridViewElementStates.Selected) != 0);
        var (fill, fg) = tag.Item2 switch
        {
            "Active Now" => (palette.SuccessSoft, palette.Success),
            "Enabled" => (palette.AccentSoft, palette.AccentLight),
            _ => (palette.SurfaceAlt, palette.TextMuted)
        };
        UiDraw.DrawBadge(e.Graphics!, e.CellBounds, Strings.T(tag.Item2), badgeFont, fill, fg);
        e.Handled = true;
    }

    private int SelectedIndex() => grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Index : -1;

    private void UpdateButtons()
    {
        var has = SelectedIndex() is >= 0 and var idx && idx < rules.Count;
        editBtn.Enabled = has;
        toggleBtn.Enabled = has;
        deleteBtn.Enabled = has;
    }

    private void AddRule(bool nightlyPreset)
    {
        var defaultAdapter = connections.FirstOrDefault();
        var seed = nightlyPreset
            ? new ScheduleRule(Guid.NewGuid().ToString("N")[..10], Strings.T("Nightly Package"), true, "02:00", "07:00", [], defaultAdapter?.Id ?? "", defaultAdapter?.DisplayName ?? "", true)
            : new ScheduleRule(Guid.NewGuid().ToString("N")[..10], "", true, "02:00", "07:00", [], defaultAdapter?.Id ?? "", defaultAdapter?.DisplayName ?? "", true);

        using var editor = new ScheduleRuleEditorDialog(seed, connections, isNew: true, palette);
        if (editor.ShowDialog(this) == DialogResult.OK && editor.ResultRule is { } created)
        {
            rules.Add(created);
            RefreshGrid();
        }
    }

    private void EditSelected()
    {
        var idx = SelectedIndex();
        if (idx < 0 || idx >= rules.Count) return;
        using var editor = new ScheduleRuleEditorDialog(rules[idx], connections, isNew: false, palette);
        if (editor.ShowDialog(this) == DialogResult.OK && editor.ResultRule is { } updated)
        {
            rules[idx] = updated;
            RefreshGrid();
        }
    }

    private void ToggleSelected()
    {
        var idx = SelectedIndex();
        if (idx < 0 || idx >= rules.Count) return;
        rules[idx] = rules[idx] with { Enabled = !rules[idx].Enabled };
        RefreshGrid();
    }

    private void DeleteSelected()
    {
        var idx = SelectedIndex();
        if (idx < 0 || idx >= rules.Count) return;
        rules.RemoveAt(idx);
        RefreshGrid();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            dialogIcon?.Dispose();
            titleFont.Dispose();
            descFont.Dispose();
            headerFont.Dispose();
            badgeFont.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class ScheduleRuleEditorDialog : Form
{
    private readonly ThemePalette palette;
    private readonly ScheduleRule seed;
    private readonly IReadOnlyList<KnownConnectionItem> connections;
    private readonly Icon? dialogIcon;

    private readonly TextBox nameBox = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly ComboBox adapterCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly FluentStepper startHour = new() { Minimum = 0, Maximum = 23, Increment = 1, UnitSuffix = "h" };
    private readonly FluentStepper startMinute = new() { Minimum = 0, Maximum = 59, Increment = 5, UnitSuffix = "m" };
    private readonly ToggleSwitch useEndSwitch = new();
    private readonly FluentStepper endHour = new() { Minimum = 0, Maximum = 23, Increment = 1, UnitSuffix = "h" };
    private readonly FluentStepper endMinute = new() { Minimum = 0, Maximum = 59, Increment = 5, UnitSuffix = "m" };
    private readonly ToggleSwitch fallbackSwitch = new();
    private readonly Dictionary<int, (RoundedButton Button, bool Selected)> dayButtons = [];
    private readonly Font descFont = new("Segoe UI", 8.25f);

    internal ScheduleRule? ResultRule { get; private set; }

    internal ScheduleRuleEditorDialog(ScheduleRule initial, IReadOnlyList<KnownConnectionItem> connections, bool isNew, ThemePalette palette)
    {
        seed = initial;
        this.connections = connections;
        this.palette = palette;

        Text = Strings.T(isNew ? "Add Schedule Rule" : "Edit Schedule Rule");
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
        ThemePalette.FitToScreen(this, 560, 480, 500, 440);

        Build();
        LoadSeed();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 1, RowCount = 8 };
        for (var i = 0; i < 7; i++) root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        Controls.Add(root);

        // Name
        var namePanel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, Margin = new(0, 0, 0, 8) };
        namePanel.Controls.Add(new Label { Text = Strings.T("Name (e.g. Nightly Package):"), AutoSize = true, ForeColor = palette.TextSecondary, Margin = new(0, 0, 0, 3) });
        nameBox.BackColor = palette.SurfaceAlt;
        nameBox.ForeColor = palette.TextPrimary;
        namePanel.Controls.Add(nameBox);
        root.Controls.Add(namePanel, 0, 0);

        // Adapter picker
        var netPanel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, Margin = new(0, 0, 0, 10) };
        netPanel.Controls.Add(new Label { Text = Strings.T("Target Internet Connection:"), AutoSize = true, ForeColor = palette.TextSecondary, Margin = new(0, 0, 0, 3) });
        adapterCombo.BackColor = palette.SurfaceAlt;
        adapterCombo.ForeColor = palette.TextPrimary;
        adapterCombo.DrawMode = DrawMode.OwnerDrawFixed;
        adapterCombo.ItemHeight = ThemePalette.Scale(this, 24);
        adapterCombo.DrawItem += (_, args) =>
        {
            if (args.Index < 0) return;
            var sel = (args.State & DrawItemState.Selected) != 0 && (args.State & DrawItemState.ComboBoxEdit) == 0;
            using var bg = new SolidBrush(sel ? palette.AccentSoft : palette.SurfaceAlt);
            args.Graphics.FillRectangle(bg, args.Bounds);
            TextRenderer.DrawText(args.Graphics, adapterCombo.Items[args.Index]?.ToString() ?? "", adapterCombo.Font,
                new Rectangle(args.Bounds.X + 6, args.Bounds.Y, args.Bounds.Width - 10, args.Bounds.Height),
                palette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        foreach (var c in connections)
            adapterCombo.Items.Add(new AdapterPick(c.Id, c.DisplayName, $"{c.DisplayName}  ({Strings.T(c.Kind)})"));
        if (!string.IsNullOrWhiteSpace(seed.AdapterId) && !connections.Any(c => c.Id == seed.AdapterId))
            adapterCombo.Items.Add(new AdapterPick(seed.AdapterId, seed.AdapterLabel, string.IsNullOrWhiteSpace(seed.AdapterLabel) ? seed.AdapterId : seed.AdapterLabel));
        netPanel.Controls.Add(adapterCombo);
        root.Controls.Add(netPanel, 0, 1);

        // Start Time
        var startRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Margin = new(0, 0, 0, 8) };
        startRow.Controls.Add(new Label { Text = Strings.T("Start Time (24h):"), AutoSize = true, ForeColor = palette.TextPrimary, Margin = new(0, 7, 10, 0) });
        startHour.ApplyTheme(palette); startHour.Width = ThemePalette.Scale(this, 118); startHour.Margin = new(0, 0, 8, 0);
        startMinute.ApplyTheme(palette); startMinute.Width = ThemePalette.Scale(this, 118);
        startRow.Controls.AddRange([startHour, startMinute]);
        root.Controls.Add(startRow, 0, 2);

        // End Time toggle + steppers
        useEndSwitch.Text = Strings.T("Use End Time Window (returns to normal mode after end time)");
        useEndSwitch.ApplyTheme(palette);
        useEndSwitch.Dock = DockStyle.Top;
        useEndSwitch.Margin = new(0, 2, 0, 6);
        useEndSwitch.CheckedChanged += (_, _) => { endHour.Enabled = useEndSwitch.Checked; endMinute.Enabled = useEndSwitch.Checked; };
        root.Controls.Add(useEndSwitch, 0, 3);

        var endRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Margin = new(0, 0, 0, 4) };
        endRow.Controls.Add(new Label { Text = Strings.T("End Time (24h):"), AutoSize = true, ForeColor = palette.TextPrimary, Margin = new(0, 7, 10, 0) });
        endHour.ApplyTheme(palette); endHour.Width = ThemePalette.Scale(this, 118); endHour.Margin = new(0, 0, 8, 0);
        endMinute.ApplyTheme(palette); endMinute.Width = ThemePalette.Scale(this, 118);
        endRow.Controls.AddRange([endHour, endMinute]);
        root.Controls.Add(endRow, 0, 4);

        root.Controls.Add(new Label { Text = Strings.T("Tip: Overnight windows like 23:00 → 07:00 are fully supported."), AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 0, 0, 8) }, 0, 5);

        // Days of week + fallback
        var daysCard = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 3, Margin = new(0, 0, 0, 8) };
        var dayHeader = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new(0, 0, 0, 4) };
        dayHeader.Controls.Add(new Label { Text = Strings.T("Days of Week:"), AutoSize = true, ForeColor = palette.TextSecondary, Margin = new(0, 6, 8, 0) });
        var everyBtn = new RoundedButton { Text = Strings.T("Every Day"), Variant = ButtonVariant.Ghost };
        var wkBtn = new RoundedButton { Text = Strings.T("Weekdays"), Variant = ButtonVariant.Ghost };
        var weBtn = new RoundedButton { Text = Strings.T("Weekends"), Variant = ButtonVariant.Ghost };
        everyBtn.Click += (_, _) => SetSelectedDays([0, 1, 2, 3, 4, 5, 6]);
        wkBtn.Click += (_, _) => SetSelectedDays([1, 2, 3, 4, 5]);
        weBtn.Click += (_, _) => SetSelectedDays([0, 6]);
        foreach (var b in new[] { everyBtn, wkBtn, weBtn }) { b.ApplyTheme(palette); b.Margin = new(0, 0, 4, 0); dayHeader.Controls.Add(b); }
        daysCard.Controls.Add(dayHeader, 0, 0);

        var dayChipFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new(0, 0, 0, 8) };
        foreach (var (dayIdx, key) in new (int, string)[] { (6, "Sat"), (0, "Sun"), (1, "Mon"), (2, "Tue"), (3, "Wed"), (4, "Thu"), (5, "Fri") })
        {
            var d = dayIdx;
            var btn = new RoundedButton { Text = Strings.T(key), Margin = new(0, 0, 5, 4) };
            btn.ApplyTheme(palette);
            btn.Click += (_, _) =>
            {
                var cur = dayButtons[d];
                dayButtons[d] = (cur.Button, !cur.Selected);
                cur.Button.Variant = !cur.Selected ? ButtonVariant.Primary : ButtonVariant.Ghost;
            };
            dayButtons[d] = (btn, true);
            dayChipFlow.Controls.Add(btn);
        }
        daysCard.Controls.Add(dayChipFlow, 0, 1);

        fallbackSwitch.Text = Strings.T("Fallback to another healthy internet if this connection goes offline");
        fallbackSwitch.ApplyTheme(palette);
        fallbackSwitch.Dock = DockStyle.Top;
        daysCard.Controls.Add(fallbackSwitch, 0, 2);
        root.Controls.Add(daysCard, 0, 6);

        // Footer buttons
        var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = ThemePalette.Scale(this, 38), FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 4, 0, 0) };
        var cancel = new RoundedButton { Text = Strings.T("Cancel"), DialogResult = DialogResult.Cancel };
        cancel.ApplyTheme(palette);
        cancel.Margin = new(8, 0, 0, 0);
        var save = new RoundedButton { Text = Strings.T("Save"), Variant = ButtonVariant.Primary };
        save.ApplyTheme(palette);
        save.Click += (_, _) => Commit();
        btns.Controls.AddRange([cancel, save]);
        AcceptButton = save;
        CancelButton = cancel;
        root.Controls.Add(btns, 0, 7);
    }

    private void LoadSeed()
    {
        nameBox.Text = seed.Name;
        var matchIdx = 0;
        for (var i = 0; i < adapterCombo.Items.Count; i++)
            if (adapterCombo.Items[i] is AdapterPick p && p.Id == seed.AdapterId) { matchIdx = i; break; }
        if (adapterCombo.Items.Count > 0) adapterCombo.SelectedIndex = matchIdx;

        if (ScheduleEvaluator.TryParseTime(seed.StartTime, out var st))
        {
            startHour.Value = st.Hour;
            startMinute.Value = st.Minute;
        }
        var hasEnd = !string.IsNullOrWhiteSpace(seed.EndTime) && ScheduleEvaluator.TryParseTime(seed.EndTime, out var et);
        useEndSwitch.Checked = hasEnd;
        endHour.Enabled = hasEnd;
        endMinute.Enabled = hasEnd;
        if (hasEnd && ScheduleEvaluator.TryParseTime(seed.EndTime, out var endT))
        {
            endHour.Value = endT.Hour;
            endMinute.Value = endT.Minute;
        }
        else
        {
            endHour.Value = 7;
            endMinute.Value = 0;
        }

        var days = seed.DaysOfWeek is { Length: > 0 } ? seed.DaysOfWeek : [0, 1, 2, 3, 4, 5, 6];
        SetSelectedDays(days);
        fallbackSwitch.Checked = seed.FallbackIfOffline;
    }

    private void SetSelectedDays(int[] days)
    {
        var set = days.ToHashSet();
        foreach (var k in dayButtons.Keys.ToArray())
        {
            var on = set.Contains(k);
            var btn = dayButtons[k].Button;
            dayButtons[k] = (btn, on);
            btn.Variant = on ? ButtonVariant.Primary : ButtonVariant.Ghost;
        }
    }

    private void Commit()
    {
        if (adapterCombo.SelectedItem is not AdapterPick pick) return;
        var st = $"{(int)startHour.Value:00}:{(int)startMinute.Value:00}";
        string? et = useEndSwitch.Checked ? $"{(int)endHour.Value:00}:{(int)endMinute.Value:00}" : null;
        var pickedDays = dayButtons.Where(p => p.Value.Selected).Select(p => p.Key).Order().ToArray();
        if (pickedDays.Length == 7) pickedDays = []; // Every day canonical form
        var name = string.IsNullOrWhiteSpace(nameBox.Text) ? $"{pick.Name} ({st})" : nameBox.Text.Trim();

        ResultRule = seed with
        {
            Name = name,
            StartTime = st,
            EndTime = et,
            DaysOfWeek = pickedDays,
            AdapterId = pick.Id,
            AdapterLabel = pick.Name,
            FallbackIfOffline = fallbackSwitch.Checked
        };
        DialogResult = DialogResult.OK;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            dialogIcon?.Dispose();
            descFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed record AdapterPick(string Id, string Name, string Label) { public override string ToString() => Label; }
}
