using NetSwitch.Core;

namespace NetSwitch;

internal sealed class ConnectionNamesDialog : Form
{
    private readonly ThemePalette palette;
    private readonly IReadOnlyList<KnownConnectionItem> connections;
    private readonly Dictionary<string, TextBox> editors = new(StringComparer.Ordinal);
    private readonly Icon? dialogIcon;

    private readonly Font titleFont = new("Segoe UI Bold", 14f, FontStyle.Bold);
    private readonly Font descFont = new("Segoe UI", 8.25f);
    private readonly Font boldFont = new("Segoe UI Semibold", 9.25f);

    internal Dictionary<string, string> ResultAliases =>
        editors.ToDictionary(p => p.Key, p => p.Value.Text.Trim(), StringComparer.Ordinal);

    internal ConnectionNamesDialog(
        IReadOnlyList<KnownConnectionItem> connections,
        IReadOnlyDictionary<string, string> currentAliases,
        bool dark)
    {
        this.connections = connections;
        palette = ThemePalette.For(dark);

        Text = Strings.T("Connection Names");
        dialogIcon = BrandIcons.LoadAppIcon();
        if (dialogIcon is not null) Icon = dialogIcon;
        Font = new("Segoe UI", 9.25f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        DoubleBuffered = true;
        ThemePalette.FitToScreen(this, 600, 440, 500, 360);

        Build(currentAliases);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void Build(IReadOnlyDictionary<string, string> currentAliases)
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16, 14, 16, 14), ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 44)));
        Controls.Add(root);

        var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 2, Margin = new(0, 0, 0, 10) };
        header.Controls.Add(new Label { Text = Strings.T("Connection Names"), AutoSize = true, Font = titleFont, ForeColor = palette.TextPrimary, Margin = new(0) });
        header.Controls.Add(new Label { Text = Strings.T("Assign custom friendly names to your internet connections (e.g. Home Fiber, Irancell Nightly)."), AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 2, 0, 0) });
        root.Controls.Add(header, 0, 0);

        var listHost = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = palette.Canvas };
        var stack = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = palette.Canvas };
        stack.ColumnStyles.Add(new(SizeType.Percent, 100));

        if (connections.Count == 0)
        {
            stack.Controls.Add(new Label
            {
                Text = Strings.T("No connections discovered yet. Wait for the first scan."),
                AutoSize = true, ForeColor = palette.TextMuted, Margin = new(6, 16, 6, 6)
            });
        }
        else
        {
            foreach (var conn in connections)
            {
                var card = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(12, 10, 12, 10), Margin = new(0, 0, 0, 8) };
                card.ApplyTheme(palette);
                var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 2, BackColor = palette.Surface };
                row.ColumnStyles.Add(new(SizeType.Percent, 100));
                row.ColumnStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 190)));
                row.ColumnStyles.Add(new(SizeType.AutoSize));

                var origLabel = new Label
                {
                    Text = Strings.F("Original: {0}  •  {1}", conn.SystemName, Strings.T(conn.Kind)),
                    AutoSize = true, Font = boldFont, ForeColor = palette.TextPrimary, BackColor = palette.Surface, Margin = new(0, 4, 8, 2)
                };
                var hintLabel = new Label
                {
                    Text = Strings.T("Leave blank to use default name"),
                    AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, BackColor = palette.Surface, Margin = new(0)
                };
                var box = new TextBox
                {
                    Dock = DockStyle.Fill,
                    MaxLength = 80,
                    Text = currentAliases.GetValueOrDefault(conn.Id) ?? "",
                    BackColor = palette.SurfaceAlt,
                    ForeColor = palette.TextPrimary,
                    BorderStyle = BorderStyle.FixedSingle,
                    Margin = new(0, 4, 6, 0)
                };
                var resetBtn = new RoundedButton { Text = Strings.T("Reset"), Variant = ButtonVariant.Ghost, Margin = new(0, 1, 0, 0) };
                resetBtn.ApplyTheme(palette);
                resetBtn.Click += (_, _) => box.Text = "";

                editors[conn.Id] = box;
                row.Controls.Add(origLabel, 0, 0);
                row.Controls.Add(box, 1, 0);
                row.SetRowSpan(box, 2);
                row.Controls.Add(resetBtn, 2, 0);
                row.SetRowSpan(resetBtn, 2);
                row.Controls.Add(hintLabel, 0, 1);

                card.Controls.Add(row);
                stack.Controls.Add(card);
            }
        }

        listHost.Controls.Add(stack);
        root.Controls.Add(listHost, 0, 1);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 6, 0, 0), Margin = new(0) };
        var cancel = new RoundedButton { Text = Strings.T("Cancel"), DialogResult = DialogResult.Cancel };
        cancel.ApplyTheme(palette);
        cancel.Margin = new(8, 0, 0, 0);
        var save = new RoundedButton { Text = Strings.T("Save"), DialogResult = DialogResult.OK, Variant = ButtonVariant.Primary };
        save.ApplyTheme(palette);
        footer.Controls.AddRange([cancel, save]);
        AcceptButton = save;
        CancelButton = cancel;
        root.Controls.Add(footer, 0, 2);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            dialogIcon?.Dispose();
            titleFont.Dispose();
            descFont.Dispose();
            boldFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
