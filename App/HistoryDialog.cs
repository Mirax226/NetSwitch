using System.Text;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class HistoryDialog : Form
{
    private readonly ThemePalette palette;
    private readonly List<SwitchEvent> events;
    private readonly Action? onClear;
    private readonly SmoothGrid grid = new() { Dock = DockStyle.Fill };
    private readonly Label summaryLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Font headerFont = new("Segoe UI Semibold", 9f);
    private readonly Font summaryFont = new("Segoe UI Semibold", 9.25f);
    private readonly Font badgeFont = new("Segoe UI Semibold", 8.25f);
    private readonly Icon? dialogIcon;

    internal HistoryDialog(List<SwitchEvent> events, Action? onClear, bool dark)
    {
        this.events = events;
        this.onClear = onClear;
        palette = ThemePalette.For(dark);

        Text = Strings.T("Switch History");
        dialogIcon = BrandIcons.LoadAppIcon();
        if (dialogIcon is not null) Icon = dialogIcon;
        Font = new("Segoe UI", 9.25f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        ThemePalette.FitToScreen(this, 780, 520, 580, 400);

        Build();
        Populate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void Build()
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new(SizeType.Absolute, 36));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 46));
        Controls.Add(layout);

        summaryLabel.ForeColor = palette.TextSecondary;
        summaryLabel.Font = summaryFont;
        layout.Controls.Add(summaryLabel);

        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Time", HeaderText = Strings.T("Time"), FillWeight = 24, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Connection", HeaderText = Strings.T("Connection"), FillWeight = 26, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Outcome", HeaderText = Strings.T("Outcome / Reason"), FillWeight = 50, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.RowTemplate.Height = ThemePalette.Scale(this, 36);
        grid.EmptyForeColor = palette.TextMuted;
        grid.EmptyMessage = Strings.T("No switch events recorded yet.");
        grid.BackgroundColor = palette.Surface;
        grid.GridColor = palette.Border;
        grid.DefaultCellStyle.BackColor = palette.Surface;
        grid.DefaultCellStyle.ForeColor = palette.TextPrimary;
        grid.DefaultCellStyle.SelectionBackColor = palette.SelectionBack;
        grid.DefaultCellStyle.SelectionForeColor = palette.TextPrimary;
        grid.DefaultCellStyle.Padding = new(8, 0, 8, 0);
        grid.ColumnHeadersDefaultCellStyle.BackColor = palette.GridHeaderBack;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = palette.TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = palette.GridHeaderBack;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = palette.TextSecondary;
        grid.ColumnHeadersDefaultCellStyle.Font = headerFont;
        grid.ColumnHeadersDefaultCellStyle.Padding = new(8, 0, 8, 0);
        grid.CellPainting += PaintOutcomeCell;

        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new(8), Margin = new(0, 4, 0, 8) };
        card.ApplyTheme(palette);
        card.Controls.Add(grid);
        layout.Controls.Add(card);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 6, 0, 0) };
        var close = new RoundedButton { Text = Strings.T("Close"), DialogResult = DialogResult.OK };
        var exportCsv = new RoundedButton { Text = Strings.T("Export CSV…") };
        exportCsv.Click += (_, _) => ExportCsv();
        var copy = new RoundedButton { Text = Strings.T("Copy All") };
        copy.Click += (_, _) => CopyAll();
        var clear = new RoundedButton { Text = Strings.T("Clear History"), Variant = ButtonVariant.Danger, Enabled = onClear is not null && events.Count > 0 };
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, Strings.T("Clear all recorded switch history?"), Strings.T("Switch History"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            onClear?.Invoke();
            Populate();
            clear.Enabled = false;
        };
        foreach (var btn in new[] { close, exportCsv, copy, clear })
        {
            btn.ApplyTheme(palette);
            btn.Margin = new(8, 0, 0, 0);
            footer.Controls.Add(btn);
        }
        layout.Controls.Add(footer);
        AcceptButton = close;
        CancelButton = close;
    }

    private void Populate()
    {
        grid.Rows.Clear();
        var switched = events.Count(e => e.Outcome.StartsWith("Switched", StringComparison.OrdinalIgnoreCase));
        var failed = events.Count - switched;
        var last = events.LastOrDefault()?.At.ToLocalTime().ToString("g") ?? "—";
        summaryLabel.Text = Strings.F("Total events: {0}   •   Successful switches: {1}   •   Failed / Notices: {2}   •   Latest: {3}", events.Count, switched, failed, last);
        foreach (var item in events.AsEnumerable().Reverse())
        {
            var idx = grid.Rows.Add(item.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), item.Connection, item.Outcome);
            grid.Rows[idx].Tag = item;
        }
        if (events.Count == 0)
            grid.Rows.Add("—", "—", Strings.T("No switch events recorded yet."));
    }

    private void PaintOutcomeCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != 2 || grid.Rows[e.RowIndex].Tag is not SwitchEvent item) return;
        e.PaintBackground(e.ClipBounds, (e.State & DataGridViewElementStates.Selected) != 0);
        var isSwitch = item.Outcome.StartsWith("Switched", StringComparison.OrdinalIgnoreCase);
        UiDraw.DrawBadge(e.Graphics!, e.CellBounds, item.Outcome, badgeFont,
            isSwitch ? palette.SuccessSoft : palette.DangerSoft,
            isSwitch ? palette.Success : palette.Danger, leftAlign: true);
        e.Handled = true;
    }

    private void ExportCsv()
    {
        using var dialog = new SaveFileDialog
        {
            Title = Strings.T("Export Switch History CSV"),
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"netswitch-history-{DateTime.Now:yyyyMMdd-HHmmss}.csv"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var csv = CsvExport.FormatSwitchHistory(events.AsEnumerable().Reverse()
                .Select(item => new SwitchRecord(item.At, item.Connection, item.Outcome)));
            File.WriteAllText(dialog.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "Export CSV", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void CopyAll()
    {
        try
        {
            var sb = new StringBuilder();
            foreach (var item in events.AsEnumerable().Reverse())
                sb.AppendLine($"{item.At.ToLocalTime():yyyy-MM-dd HH:mm:ss}\t{item.Connection}\t{item.Outcome}");
            Clipboard.SetText(sb.Length == 0 ? "No switch events recorded." : sb.ToString());
        }
        catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            dialogIcon?.Dispose();
            headerFont.Dispose();
            summaryFont.Dispose();
            badgeFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
