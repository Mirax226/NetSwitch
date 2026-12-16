using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json;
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
    private readonly Dictionary<string, Icon> indicators;
    private readonly Label heading = new() { AutoSize = true, Font = new("Segoe UI", 20, FontStyle.Bold), Text = "NetSwitch" };
    private readonly Label summary = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new(8, 0, 0, 0) };
    private readonly Label notice = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new(8, 0, 8, 0) };
    private readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, MultiSelect = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None, RowTemplate = { Height = 32 },
        ColumnHeadersHeight = 32, EnableHeadersVisualStyles = false
    };
    private readonly ComboBox modes = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 112 };
    private readonly Button toggle = new() { AutoSize = true, Text = "Pause Monitoring" };
    private readonly Button armButton = new() { AutoSize = true, Text = "Enable Switching" };
    private ToolStripMenuItem trayActive = null!;
    private ToolStripMenuItem trayToggle = null!;
    private readonly Dictionary<Mode, ToolStripMenuItem> trayModes = [];
    private readonly List<SwitchEvent> events;
    private readonly bool startInTray;
    private readonly Soak? soak;
    private Monitoring monitor;
    private Settings settings;
    private MonitorSnapshot? snapshot;
    private CancellationTokenSource? activeCycle;
    private Task? cycle;
    private Task? manualSwitch;
    private DateTimeOffset next = DateTimeOffset.UtcNow;
    private DateTimeOffset? lastSwitch;
    private DateTimeOffset nextRetry;
    private string? lastManualAlert;
    private string status = "";
    private bool armed, paused, exiting, rendered, busy, manualAlert;

    internal Dashboard(bool startInTray, bool arm, bool restore, Soak? soak)
    {
        this.startInTray = startInTray;
        this.soak = soak;
        routing = new(windows, Preferences.Journal);
        monitor = new(windows);
        try { settings = soak is null ? Preferences.Validate(JsonFile.Read<Settings>(Preferences.Config) ?? new()) : new(); }
        catch (Exception error) { settings = new() { SpeedEnabled = false }; status = $"Settings could not be loaded. {error.Message}"; }
        try { events = soak is null ? JsonFile.Read<List<SwitchEvent>>(Preferences.History) ?? [] : []; }
        catch (Exception error) { events = []; status = $"History could not be loaded. {error.Message}"; }

        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        indicators = new Dictionary<string, Icon>
        {
            ["Off"] = Indicator(Color.FromArgb(119, 130, 148)), ["Healthy"] = Indicator(Color.FromArgb(43, 171, 106)),
            ["Degraded"] = Indicator(Color.FromArgb(238, 176, 40)), ["Offline"] = Indicator(Color.FromArgb(220, 76, 80))
        };
        tray.Icon = indicators["Off"];
        Build();
        SetMode(settings.Mode, save: false);
        Theme();
        lastSwitch = events.LastOrDefault(item => item.Outcome == "Switched")?.At;

        if (soak is null && routing.RecoveryPending)
        {
            if (Program.Elevated) TryRestore();
            else status = "Recovery pending. Use Restore Windows Defaults to complete it with Administrator access.";
        }
        else if (restore) status = "No saved routing changes to restore.";
        if (arm && Program.Elevated && !routing.RecoveryPending && !restore) armed = true;
        armButton.Enabled = !armed;
        clock.Tick += (_, _) => Tick();
        clock.Start();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (startInTray) Hide();
        soak?.Ready(tray.Visible && tray.Icon is not null, tray.ContextMenuStrip?.Items.Count ?? 0);
    }

    protected override bool ShowWithoutActivation => startInTray;

    private void Build()
    {
        Text = "NetSwitch";
        Font = new("Segoe UI", 10);
        MinimumSize = new(760, 500);
        ClientSize = new(1130, 610);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(18), ColumnCount = 1, RowCount = 6 };
        foreach (var height in new[] { 50, 64, 74 }) layout.RowStyles.Add(new(SizeType.Absolute, height));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Absolute, 72));
        layout.RowStyles.Add(new(SizeType.Absolute, 48));
        Controls.Add(layout);
        layout.Controls.Add(heading);
        layout.Controls.Add(summary);

        var actions = Bar();
        actions.Controls.Add(modes);
        toggle.Click += (_, _) => TogglePause();
        actions.Controls.Add(toggle);
        armButton.Click += (_, _) => EnableSwitching();
        actions.Controls.Add(armButton);
        actions.Controls.Add(Action("Restore Windows Defaults", Restore));
        actions.Controls.Add(Action("Settings", EditSettings));
        actions.Controls.Add(Action("Switch History", ShowHistory));
        layout.Controls.Add(actions);
        modes.Items.AddRange(["Smart Auto", "Priority", "Manual"]);
        modes.SelectedIndexChanged += (_, _) => { if (modes.SelectedIndex >= 0) SetMode((Mode)modes.SelectedIndex); };

        foreach (var column in new (string Name, float Width)[]
        {
            ("Network", 155), ("Type", 95), ("Health", 78), ("Score", 45), ("Latency", 62),
            ("Probe loss", 67), ("Jitter", 54), ("Speed", 64), ("Priority", 51), ("Route", 70)
        })
        {
            var index = grid.Columns.Add(column.Name, column.Name);
            grid.Columns[index].FillWeight = column.Width;
            grid.Columns[index].SortMode = DataGridViewColumnSortMode.NotSortable;
        }
        grid.CellDoubleClick += (_, args) => { if (args.RowIndex >= 0) ShowDetails(); };
        layout.Controls.Add(grid);
        var adapterActions = Bar();
        adapterActions.Controls.Add(Action("Move Up", () => MovePriority(-1)));
        adapterActions.Controls.Add(Action("Move Down", () => MovePriority(1)));
        adapterActions.Controls.Add(Action("Rename", Rename));
        adapterActions.Controls.Add(Action("Exclude / Include", () => ChangeAdapter(options => options with { Excluded = !options.Excluded })));
        adapterActions.Controls.Add(Action("Toggle Speed Test", () => ChangeAdapter(options => options with { DisableSpeed = !options.DisableSpeed })));
        adapterActions.Controls.Add(Action("Use Manually", Manual));
        adapterActions.Controls.Add(Action("Network Details", ShowDetails));
        layout.Controls.Add(adapterActions);
        layout.Controls.Add(notice);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open NetSwitch", null, (_, _) => Open());
        trayActive = new ToolStripMenuItem("Active Connection: —") { Enabled = false };
        menu.Items.Add(trayActive);
        menu.Items.Add(new ToolStripSeparator());
        foreach (var mode in Enum.GetValues<Mode>())
        {
            var item = new ToolStripMenuItem(ModeName(mode), null, (_, _) => SetMode(mode));
            trayModes.Add(mode, item);
            menu.Items.Add(item);
        }
        trayToggle = new ToolStripMenuItem("Pause", null, (_, _) => TogglePause());
        menu.Items.Add(trayToggle);
        menu.Items.Add("Restore Original Settings", null, (_, _) => Restore());
        menu.Items.Add("Exit", null, (_, _) => Exit());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Open();
    }

    private static FlowLayoutPanel Bar() => new()
    {
        Dock = DockStyle.Fill, WrapContents = true, Padding = new(0, 6, 0, 4)
    };

    private static Button Action(string label, Action click)
    {
        var button = new Button { Text = label, AutoSize = true, MinimumSize = new(0, 28) };
        button.Click += (_, _) => click();
        return button;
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
        var started = DateTimeOffset.UtcNow;
        var readPaused = paused;
        try
        {
            // Clone options so edits on the UI thread cannot race probes or native reads.
            var options = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
            var result = await Task.Run(() => monitor.Read(options, readPaused, cancellation.Token), cancellation.Token);
            if (cancellation.IsCancellationRequested || exiting) return;
            snapshot = result;
            soak?.Cycle(result.Networks.Length);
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
                    tray.ShowBalloonTip(4500, "NetSwitch", "Windows is unable to use the selected manual connection.", ToolTipIcon.Warning);
                }
                if (!unhealthy) manualAlert = false;
            }
            if (!armed || (result.Overlay && !result.OverlayManaged) || DateTimeOffset.UtcNow < nextRetry || cancellation.IsCancellationRequested) return;
            var target = policy.Choose(settings, automatic, result.Active, DateTimeOffset.UtcNow, lastSwitch);
            if (target is not null) await SwitchTo(target);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { status = error.Message; soak?.Error(error); }
        finally
        {
            activeCycle = null;
            next = started.AddSeconds(settings.IntervalSeconds);
        }
    }

    private async Task SwitchTo(string id)
    {
        if (busy || !armed || snapshot is null) return;
        var target = snapshot.Networks.FirstOrDefault(item => item.Adapter.Id == id && item.Adapter.Eligible);
        if (target is null || Excluded(id)) return;
        var families = new HashSet<int>();
        if (target.Quality?.IPv4 == true) families.Add(2);
        if (target.Quality?.IPv6 == true) families.Add(23);
        if (families.Count == 0) { status = "Wait for a successful direct HTTPS check on this connection."; return; }
        var managed = snapshot.Networks.Where(item => item.Adapter.Eligible && !Excluded(item.Adapter.Id))
            .Select(item => item.Adapter.Id).ToHashSet(StringComparer.Ordinal);
        var destinations = Probes.Endpoints(settings).Where(endpoint => families.Contains((int)endpoint.Address.AddressFamily)).ToArray();
        var timeout = settings.TimeoutMs;
        var name = DisplayName(target.Adapter);
        busy = true;
        try
        {
            var overlayManaged = snapshot.Overlay && snapshot.OverlayManaged;
            await Task.Run(() =>
            {
                // Recheck the current egress before writes, including after a manual selection.
                var adapters = WindowsNetwork.Discover(windows.Read());
                if (!overlayManaged && destinations.Any(endpoint => WindowsNetwork.Best(endpoint.Address) is { } path &&
                    path.Index != target.Adapter.Index && !adapters.Any(adapter => adapter.Index == path.Index && managed.Contains(adapter.Id))))
                    throw new InvalidOperationException("An unmanaged route has precedence for a test destination.");
                routing.Switch(id, managed, families, () =>
                    Probes.VerifyDefault(target.Adapter, destinations, timeout, overlayManaged, windows).GetAwaiter().GetResult());
            });
            lastSwitch = DateTimeOffset.UtcNow;
            status = $"Switched to {name}.";
            Log(name, "Switched");
        }
        catch (Exception error)
        {
            nextRetry = DateTimeOffset.UtcNow.AddSeconds(Math.Max(10, settings.CooldownSeconds));
            status = $"Switch unsuccessful. {error.Message}";
            Log(name, status);
            try
            {
                if (JsonFile.Read<RouteJournal>(Preferences.Journal)?.Pending is not null)
                {
                    armed = false;
                    armButton.Enabled = true;
                }
            }
            catch (Exception journalError) { status += $" Recovery read failed. {journalError.Message}"; armed = false; }
        }
        finally { busy = false; }
    }

    private void Render()
    {
        if (snapshot is null) return;
        var selected = Selected()?.Adapter.Id;
        var top = grid.FirstDisplayedScrollingRowIndex;
        grid.SuspendLayout();
        grid.Rows.Clear();
        foreach (var (item, index) in snapshot.Networks.Select((item, index) => (item, index)))
        {
            var adapter = item.Adapter;
            var quality = paused ? null : item.Quality;
            var route = adapter.Id == snapshot.Active ? "Active" :
                snapshot.Preferred.Values.Any(paths => paths.Contains(adapter.Index)) ? "Preferred" : "Standby";
            var glyph = adapter.Kind switch { "Wi-Fi" => "◔", "USB tethering" => "↔", "Mobile broadband" => "▴", _ => "◇" };
            var row = grid.Rows[grid.Rows.Add($"{glyph}  {DisplayName(adapter)}", adapter.Kind,
                Excluded(adapter.Id) ? "Excluded" : paused ? "Paused" : !adapter.Up ? "Offline" :
                quality?.Status.ToString() ?? "Unknown", quality?.State.Score?.ToString() ?? "—",
                Metric(quality?.Latency, "ms"), Metric(quality?.Loss, "%"), Metric(quality?.Jitter, "ms"),
                Metric(quality?.Mbps, "Mb/s"), index + 1, route)];
            row.Tag = item;
            if (selected == adapter.Id) row.Selected = true;
        }
        if (top >= 0 && top < grid.RowCount) grid.FirstDisplayedScrollingRowIndex = top;
        if (selected is not null && grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Tag is Readout match &&
            match.Adapter.Id == selected) grid.CurrentCell = grid.SelectedRows[0].Cells[0];
        grid.ResumeLayout();
        rendered = true;
        DrawSummary();
    }

    private void DrawSummary()
    {
        var active = snapshot?.Networks.FirstOrDefault(item => item.Adapter.Id == snapshot.Active);
        var quality = paused ? null : active?.Quality;
        var name = active is null ? "—" : DisplayName(active.Adapter);
        if (snapshot?.Overlay == true)
            name = snapshot.OverlayManaged
                ? (active is null ? "Proxy/TUN overlay" : $"{name} (Proxy/TUN)")
                : (active is null ? "Unmanaged route" : $"{name} / unmanaged route");
        var last = lastSwitch?.ToLocalTime().ToString("HH:mm:ss") ?? "—";
        var check = paused ? "Paused" : cycle is { IsCompleted: false } ? "Checking" :
            $"{Math.Max(0, (int)Math.Ceiling((next - DateTimeOffset.UtcNow).TotalSeconds))} s";
        var value = $"Active connection   {name}     •     {ModeName(settings.Mode)}     •     " +
                    $"{(paused ? "Paused" : quality?.Status.ToString() ?? "Unknown")}\n" +
                    $"Score {quality?.State.Score?.ToString() ?? "—"}    Latency {Metric(quality?.Latency, "ms")}    " +
                    $"Probe loss {Metric(quality?.Loss, "%")}    Jitter {Metric(quality?.Jitter, "ms")}    Speed {Metric(quality?.Mbps, "Mb/s")}\n" +
                    $"Last switch {last}     •     Next check {check}";
        if (summary.Text != value) summary.Text = value;
        var message = paused ? "Monitoring paused." : armed ? "Switching enabled." : "Monitoring only. Enable switching to change routing.";
        var footer = $"{message}  {snapshot?.RouteStatus} {status}".Trim();
        if (notice.Text != footer) notice.Text = footer;
        var trayLine = $"Active Connection: {name}";
        if (trayActive.Text != trayLine) trayActive.Text = trayLine;
        var key = paused || !rendered ? "Off" :
            quality?.Status is Health.Excellent or Health.Good ? "Healthy" :
            quality?.Status == Health.Offline || (snapshot?.Networks.Any(item => item.Quality?.Https == true) == false &&
                snapshot.Networks.Any(item => item.Quality?.Status == Health.Offline)) ? "Offline" : "Degraded";
        if (!ReferenceEquals(tray.Icon, indicators[key])) tray.Icon = indicators[key];
        var text = $"{(soak is null ? "NetSwitch" : "NetSwitch test")} • {key}";
        if (tray.Text != text) tray.Text = text;
    }

    private static string Metric(double? value, string unit) => value.HasValue ? $"{value:0.#} {unit}" : "—";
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
        if (modes.SelectedIndex != (int)mode) modes.SelectedIndex = (int)mode;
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

    private void Rename()
    {
        if (Selected() is not { } item) return;
        var alias = TextDialog("Display Name", DisplayName(item.Adapter), false);
        if (alias is not null) ChangeAdapter(options => options with { Alias = alias.Trim() });
    }

    private void ChangeAdapter(Func<AdapterSettings, AdapterSettings> change)
    {
        if (busy || Selected() is not { } item) return;
        var id = item.Adapter.Id;
        var previous = Options(id);
        var updated = change(previous);
        if (armed && previous.Excluded != updated.Excluded)
        {
            status = "Restore Windows Defaults before changing managed membership.";
            return;
        }
        settings.Adapters[id] = updated;
        Save();
        Render();
    }

    private async void Manual()
    {
        if (busy || Selected() is not { } item) return;
        if (!armed) { status = "Enable switching before selecting a manual connection."; return; }
        if (paused) { status = "Resume monitoring to verify the manual connection."; return; }
        SetMode(Mode.Manual);
        settings.ManualAdapterId = item.Adapter.Id;
        Save();
        manualSwitch = SwitchTo(item.Adapter.Id);
        await manualSwitch;
    }

    private void ShowDetails()
    {
        if (Selected() is not { } item) return;
        var adapter = item.Adapter;
        var quality = item.Quality;
        var routes = string.Join("\n", adapter.Routes.Select(route =>
            $"IPv{(route.Key.Family == 2 ? 4 : 6)}  gateway {route.Key.Gateway}   interface metric {route.InterfaceMetric}   route metric {route.Metric}"));
        MessageBox.Show(this, $"{DisplayName(adapter)}  •  {adapter.Kind}\nAdapter  {adapter.Name}  /  {adapter.Id}\n" +
            $"Link  {(adapter.Up ? "Connected" : "Disconnected")}\nAddresses  {string.Join(", ", adapter.Addresses.Select(ip => ip.ToString()))}\n" +
            $"{routes}\nDirect DNS  {Yes(quality?.Dns)}   Direct HTTPS  {Yes(quality?.Https)}\n" +
            $"HTTPS by family  IPv4 {Yes(quality?.IPv4)}  /  IPv6 {Yes(quality?.IPv6)}\n" +
            $"Speed test  {(settings.SpeedEnabled && !Options(adapter.Id).DisableSpeed ? "Enabled" : "Disabled")}",
            "Network Details");
    }

    private static string Yes(bool? value) => value == true ? "Reachable" : value == false ? "Unreachable" : "Unknown";

    private async void TogglePause()
    {
        if (busy) return;
        paused = !paused;
        toggle.Text = paused ? "Start Monitoring" : "Pause Monitoring";
        trayToggle.Text = paused ? "Resume" : "Pause";
        await ResetMonitoring();
    }

    private async Task ResetMonitoring()
    {
        busy = true;
        try
        {
            activeCycle?.Cancel();
            if (cycle is not null) await cycle;
            monitor.Dispose();
            monitor = new(windows);
            next = DateTimeOffset.UtcNow;
            if (paused) Render();
        }
        finally { busy = false; }
    }

    private void EnableSwitching()
    {
        if (busy || soak is not null) return;
        if (!Program.Elevated) { Elevate("--arm"); return; }
        if (routing.RecoveryPending && !TryRestore()) return;
        armed = true;
        armButton.Enabled = false;
        status = "";
    }

    private void Restore()
    {
        if (busy || soak is not null) return;
        if (routing.RecoveryPending && !Program.Elevated) { Elevate("--restore"); return; }
        TryRestore();
    }

    private bool TryRestore()
    {
        armed = false;
        armButton.Enabled = true;
        try
        {
            routing.Restore();
            status = "Windows routing settings restored. Switching is disabled.";
            return true;
        }
        catch (Exception error)
        {
            status = $"Recovery still pending. {error.Message}";
            return false;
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
            var startup = Preferences.Startup;
            using var dialog = new SettingsDialog(settings, startup, IsDark());
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Value is not { } updated) return;
            if (busy) { status = "A route operation is in progress. Try saving again shortly."; return; }
            JsonFile.Write(Preferences.Config, updated);
            settings = updated;
            SetMode(settings.Mode, save: false);
            Theme();
            await ResetMonitoring();
            status = "Settings saved.";
            if (dialog.StartWithWindows != startup) Preferences.Startup = dialog.StartWithWindows;
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "Settings"); }
    }

    private string? TextDialog(string title, string original, bool multiline, bool readOnly = false)
    {
        using var dialog = new Form
        {
            Text = title, ClientSize = multiline ? new(690, 540) : new(430, 100), MinimizeBox = false,
            MaximizeBox = false, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, Font = Font
        };
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(12), RowCount = 2, ColumnCount = 1 };
        panel.RowStyles.Add(new(SizeType.Percent, 100));
        panel.RowStyles.Add(new(SizeType.Absolute, 38));
        var input = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = multiline, Text = original.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n"),
            ScrollBars = multiline ? ScrollBars.Both : ScrollBars.None, WordWrap = !multiline, ReadOnly = readOnly,
            MaxLength = multiline ? 200000 : 100
        };
        var commands = Bar();
        var ok = new Button { Text = readOnly ? "Close" : "Save", DialogResult = DialogResult.OK, AutoSize = true };
        commands.Controls.Add(ok);
        if (!readOnly)
        {
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            commands.Controls.Add(cancel);
            dialog.CancelButton = cancel;
        }
        panel.Controls.Add(input);
        panel.Controls.Add(commands);
        dialog.Controls.Add(panel);
        dialog.AcceptButton = ok;
        return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
    }

    private void ShowHistory() => TextDialog("Switch History", events.Count == 0 ? "No switches recorded." :
        string.Join("\n", events.AsEnumerable().Reverse().Select(item => $"{item.At.ToLocalTime():g}   {item.Connection}   {item.Outcome}")),
        true, readOnly: true);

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
        var dark = IsDark();
        BackColor = dark ? Color.FromArgb(24, 28, 36) : Color.FromArgb(242, 245, 249);
        ForeColor = dark ? Color.FromArgb(237, 241, 247) : Color.FromArgb(27, 38, 55);
        var panel = dark ? Color.FromArgb(32, 38, 49) : Color.White;
        grid.BackgroundColor = panel;
        grid.GridColor = dark ? Color.FromArgb(62, 70, 88) : Color.FromArgb(226, 232, 241);
        grid.DefaultCellStyle.BackColor = panel;
        grid.DefaultCellStyle.ForeColor = ForeColor;
        grid.DefaultCellStyle.SelectionBackColor = dark ? Color.FromArgb(43, 69, 108) : Color.FromArgb(219, 234, 254);
        grid.DefaultCellStyle.SelectionForeColor = ForeColor;
        grid.ColumnHeadersDefaultCellStyle.BackColor = dark ? Color.FromArgb(39, 49, 65) : Color.FromArgb(230, 238, 250);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = ForeColor;
        heading.ForeColor = dark ? Color.FromArgb(142, 194, 255) : Color.FromArgb(31, 90, 162);
        foreach (var button in Descendants(this).OfType<Button>())
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = grid.GridColor;
            button.BackColor = panel;
            button.ForeColor = ForeColor;
        }
        modes.BackColor = panel;
        modes.ForeColor = ForeColor;
    }

    private bool IsDark() => settings.Theme == "Dark" || settings.Theme == "Follow System" && Preferences.DarkSystem;

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        const int WmSettingChange = 0x001A;
        if (message.Msg == WmSettingChange && settings?.Theme == "Follow System") Theme();
    }

    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

    private static Icon Indicator(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphic = Graphics.FromImage(bitmap);
        using var fill = new SolidBrush(color);
        using var pen = new Pen(Color.White, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphic.SmoothingMode = SmoothingMode.AntiAlias;
        graphic.FillEllipse(fill, 2, 2, 28, 28);
        graphic.DrawLines(pen, [new Point(7, 13), new Point(24, 13), new Point(20, 9)]);
        graphic.DrawLines(pen, [new Point(25, 19), new Point(8, 19), new Point(12, 23)]);
        var handle = bitmap.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);

    private void Open()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private async void Exit()
    {
        if (exiting) return;
        exiting = true;
        activeCycle?.Cancel();
        if (cycle is not null) await cycle;
        if (manualSwitch is not null) await manualSwitch;
        if (soak is null && Program.Elevated && routing.RecoveryPending && !TryRestore())
        {
            MessageBox.Show(this, status, "NetSwitch Recovery", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        Close();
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
        clock.Dispose();
        monitor.Dispose();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Dispose();
        foreach (var icon in indicators.Values) icon.Dispose();
        base.OnFormClosing(e);
    }
}
