using System.Text.Json;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed class SettingsDialog : Form
{
    private sealed record EndpointSettings(List<ProbeTarget> Targets, string SpeedUrl, string SpeedIPv4, string SpeedIPv6);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly Settings choices;
    private readonly CheckBox startup;
    private readonly ComboBox theme;
    private readonly TextBox endpoints;
    internal Settings? Value { get; private set; }
    internal bool StartWithWindows => startup.Checked;

    internal SettingsDialog(Settings settings, bool startWithWindows, bool dark)
    {
        choices = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
        Text = "NetSwitch Settings";
        Font = new("Segoe UI", 10);
        MinimumSize = new(520, 460);
        ClientSize = new(650, 540);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(12), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new(SizeType.Absolute, 48));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 42));
        Controls.Add(layout);

        var general = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new(0, 7, 0, 0) };
        startup = new CheckBox { Text = "Start with Windows", AutoSize = true, Checked = startWithWindows, Margin = new(3, 5, 24, 3) };
        general.Controls.Add(startup);
        general.Controls.Add(new Label { Text = "Appearance", AutoSize = true, Margin = new(3, 6, 3, 3) });
        theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
        theme.Items.AddRange(["Follow System", "Dark", "Light"]);
        theme.SelectedItem = settings.Theme;
        general.Controls.Add(theme);
        layout.Controls.Add(general);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var monitoring = new TabPage("Monitoring");
        var properties = new PropertyGrid
        {
            Dock = DockStyle.Fill, SelectedObject = choices, ToolbarVisible = false, HelpVisible = false,
            PropertySort = PropertySort.Alphabetical
        };
        monitoring.Controls.Add(properties);
        tabs.TabPages.Add(monitoring);

        var targets = new TabPage("Test Destinations");
        endpoints = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new("Consolas", 10),
            Text = JsonSerializer.Serialize(new EndpointSettings(choices.Targets, choices.SpeedUrl, choices.SpeedIPv4, choices.SpeedIPv6),
                Json).Replace("\n", "\r\n")
        };
        targets.Controls.Add(endpoints);
        targets.Controls.Add(new Label
        {
            Text = "Use HTTPS URLs and the matching public IPv4 or IPv6 addresses. An empty address skips that family.",
            Dock = DockStyle.Top, Height = 42, Padding = new(6)
        });
        tabs.TabPages.Add(targets);
        layout.Controls.Add(tabs);

        var commands = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var save = new Button { Text = "Save", AutoSize = true };
        save.Click += (_, _) => Save();
        commands.Controls.AddRange([cancel, save]);
        AcceptButton = save;
        CancelButton = cancel;
        layout.Controls.Add(commands);

        if (!dark) return;
        BackColor = Color.FromArgb(24, 28, 36);
        ForeColor = Color.FromArgb(237, 241, 247);
        var panel = Color.FromArgb(32, 38, 49);
        properties.ViewBackColor = panel;
        properties.ViewForeColor = ForeColor;
        properties.LineColor = Color.FromArgb(62, 70, 88);
        properties.BackColor = panel;
        properties.ForeColor = ForeColor;
        targets.BackColor = panel;
        targets.ForeColor = ForeColor;
        endpoints.BackColor = panel;
        endpoints.ForeColor = ForeColor;
        theme.BackColor = panel;
        theme.ForeColor = ForeColor;
    }

    private void Save()
    {
        try
        {
            var targets = JsonSerializer.Deserialize<EndpointSettings>(endpoints.Text, Json)
                ?? throw new InvalidDataException("Test destinations are empty.");
            choices.Targets = targets.Targets;
            choices.SpeedUrl = targets.SpeedUrl;
            choices.SpeedIPv4 = targets.SpeedIPv4;
            choices.SpeedIPv6 = targets.SpeedIPv6;
            choices.Theme = (string)theme.SelectedItem!;
            Value = Preferences.Validate(choices);
            DialogResult = DialogResult.OK;
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "Settings"); }
    }
}
