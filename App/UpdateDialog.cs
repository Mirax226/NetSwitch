using NetSwitch.Core;

namespace NetSwitch;

internal sealed class UpdateDialog : Form
{
    private readonly ThemePalette palette;
    private readonly Action<string, bool, bool> onSaveUpdatePrefs;
    private readonly Action<string> onApplyAndRestart;
    private readonly Icon? dialogIcon;

    private readonly TextBox sourceBox = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
    private readonly ToggleSwitch autoCheckSwitch = new();
    private readonly ToggleSwitch autoInstallSwitch = new();
    private readonly RoundedButton checkButton = new() { Text = Strings.T("Check for Updates"), Variant = ButtonVariant.Primary };
    private readonly RoundedButton localFileButton = new() { Text = Strings.T("Install from Local ZIP / EXE…"), Variant = ButtonVariant.Default };
    private readonly RoundedButton installButton = new() { Text = Strings.T("Install & Restart"), Variant = ButtonVariant.Primary, Enabled = false };
    private readonly ProgressBar progressBar = new() { Dock = DockStyle.Fill, Minimum = 0, Maximum = 100, Style = ProgressBarStyle.Continuous, Visible = false };
    private readonly Label statusLabel = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TextBox notesBox = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle };

    private readonly Font titleFont = new("Segoe UI Bold", 14.5f, FontStyle.Bold);
    private readonly Font sectionFont = new("Segoe UI Semibold", 9.25f);
    private readonly Font descFont = new("Segoe UI", 8.25f);
    private readonly Font boldFont = new("Segoe UI Semibold", 9f);

    private UpdateReleaseInfo? pendingRelease;
    private StagedUpdate? stagedUpdate;
    private CancellationTokenSource? cts;

    internal UpdateDialog(
        string currentSourceUrl,
        bool autoCheckEnabled,
        bool autoInstallEnabled,
        UpdateReleaseInfo? precheckedRelease,
        bool dark,
        Action<string, bool, bool> onSaveUpdatePrefs,
        Action<string> onApplyAndRestart)
    {
        this.onSaveUpdatePrefs = onSaveUpdatePrefs;
        this.onApplyAndRestart = onApplyAndRestart;
        palette = ThemePalette.For(dark);

        Text = Strings.T("NetSwitch Updates");
        dialogIcon = BrandIcons.LoadAppIcon();
        if (dialogIcon is not null) Icon = dialogIcon;
        Font = new("Segoe UI", 9.25f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = palette.Canvas;
        ForeColor = palette.TextPrimary;
        DoubleBuffered = true;
        ThemePalette.FitToScreen(this, 680, 540, 580, 480);

        sourceBox.Text = UpdateSourceParser.ResolveEffectiveSource(currentSourceUrl);
        autoCheckSwitch.Checked = autoCheckEnabled;
        autoCheckSwitch.Text = Strings.T("Automatically check for updates on startup");
        autoInstallSwitch.Checked = autoInstallEnabled;
        autoInstallSwitch.Text = Strings.T("Auto-download and install updates automatically");

        Build();

        if (precheckedRelease is not null)
        {
            pendingRelease = precheckedRelease;
            statusLabel.ForeColor = palette.Success;
            statusLabel.Text = Strings.F("New version v{0} is available!", precheckedRelease.Version);
            notesBox.Text = string.IsNullOrWhiteSpace(precheckedRelease.Notes)
                ? $"v{precheckedRelease.Version} — {precheckedRelease.FileName}"
                : precheckedRelease.Notes;
            installButton.Text = Strings.T("Download & Install");
            installButton.Enabled = true;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemePalette.ApplyTitleBar(this, palette.Dark);
    }

    private void Build()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16, 14, 16, 14), ColumnCount = 1, RowCount = 5 };
        root.ColumnStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 70)));
        root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 44)));
        Controls.Add(root);

        // Header
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new(0, 0, 0, 8) };
        header.ColumnStyles.Add(new(SizeType.Percent, 100));
        header.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 26)));
        header.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 18)));
        header.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 18)));
        header.Controls.Add(new Label { Text = Strings.T("Software Update"), Dock = DockStyle.Fill, AutoEllipsis = true, Font = titleFont, ForeColor = palette.TextPrimary, Margin = new(0) }, 0, 0);
        header.Controls.Add(new Label { Text = Strings.T("Update NetSwitch directly inside the app from GitHub, a custom server, or a local ZIP/EXE package."), Dock = DockStyle.Fill, AutoEllipsis = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0) }, 0, 1);
        header.Controls.Add(new Label
        {
            Text = $"{Strings.F("Current Version: v{0}", AppUpdater.CurrentVersion)}   •   {Strings.F("Install Path: {0}", Application.ExecutablePath)}",
            Dock = DockStyle.Fill, AutoEllipsis = true, Font = descFont, ForeColor = palette.AccentLight, Margin = new(0)
        }, 0, 2);
        root.Controls.Add(header, 0, 0);

        // Card 1: Online / Folder Update Source
        var onlineCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 10, 14, 10), Margin = new(0, 0, 0, 10) };
        onlineCard.ApplyTheme(palette);
        var onlineTable = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 6, BackColor = palette.Surface };
        onlineTable.ColumnStyles.Add(new(SizeType.Percent, 100));
        onlineTable.ColumnStyles.Add(new(SizeType.AutoSize));

        var h1 = new Label { Text = Strings.T("ONLINE / FOLDER UPDATE SOURCE"), UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 6) };
        onlineTable.Controls.Add(h1, 0, 0); onlineTable.SetColumnSpan(h1, 2);

        var lblSrc = new Label { Text = Strings.T("Update Source (GitHub owner/repo, manifest JSON URL, or folder):"), UseMnemonic = false, Dock = DockStyle.Fill, AutoEllipsis = true, Height = ThemePalette.Scale(this, 18), Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 0, 0, 4) };
        onlineTable.Controls.Add(lblSrc, 0, 1); onlineTable.SetColumnSpan(lblSrc, 2);

        sourceBox.BackColor = palette.SurfaceAlt;
        sourceBox.ForeColor = palette.TextPrimary;
        sourceBox.Margin = new(0, 3, 8, 6);
        checkButton.ApplyTheme(palette);
        checkButton.Margin = new(0, 0, 0, 6);
        checkButton.Click += async (_, _) => await CheckOnlineAsync();
        onlineTable.Controls.Add(sourceBox, 0, 2);
        onlineTable.Controls.Add(checkButton, 1, 2);

        var mirrorRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = palette.Surface, Margin = new(0, 0, 0, 6) };
        mirrorRow.Controls.Add(new Label { Text = Strings.T("Quick Mirror:"), AutoSize = true, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 8, 6, 0) });
        var driveMirrorBtn = new RoundedButton { Text = "Google Drive", Variant = ButtonVariant.Ghost, Margin = new(0, 0, 6, 0) };
        driveMirrorBtn.ApplyTheme(palette);
        driveMirrorBtn.Click += (_, _) => { sourceBox.Text = UpdateSourceParser.DefaultUpdateSourceUrl; SavePrefs(); };
        var ghMirrorBtn = new RoundedButton { Text = $"GitHub ({UpdateSourceParser.DefaultGitHubRepo})", Variant = ButtonVariant.Ghost, Margin = new(0) };
        ghMirrorBtn.ApplyTheme(palette);
        ghMirrorBtn.Click += (_, _) => { sourceBox.Text = UpdateSourceParser.DefaultGitHubRepo; SavePrefs(); };
        mirrorRow.Controls.AddRange([driveMirrorBtn, ghMirrorBtn]);
        onlineTable.Controls.Add(mirrorRow, 0, 3); onlineTable.SetColumnSpan(mirrorRow, 2);

        autoCheckSwitch.ApplyTheme(palette);
        autoCheckSwitch.Dock = DockStyle.Top;
        autoCheckSwitch.CheckedChanged += (_, _) => SavePrefs();
        onlineTable.Controls.Add(autoCheckSwitch, 0, 4); onlineTable.SetColumnSpan(autoCheckSwitch, 2);

        autoInstallSwitch.ApplyTheme(palette);
        autoInstallSwitch.Dock = DockStyle.Top;
        autoInstallSwitch.Margin = new(0, 4, 0, 0);
        autoInstallSwitch.CheckedChanged += (_, _) => SavePrefs();
        onlineTable.Controls.Add(autoInstallSwitch, 0, 5); onlineTable.SetColumnSpan(autoInstallSwitch, 2);

        onlineCard.Controls.Add(onlineTable);
        root.Controls.Add(onlineCard, 0, 1);

        // Card 2: Offline / Local Package Update
        var localCard = new CardPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(14, 10, 14, 10), Margin = new(0, 0, 0, 10) };
        localCard.ApplyTheme(palette);
        var localTable = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, BackColor = palette.Surface };
        localTable.ColumnStyles.Add(new(SizeType.Percent, 100));
        localTable.ColumnStyles.Add(new(SizeType.AutoSize));
        var h2 = new Label { Text = Strings.T("OFFLINE / LOCAL PACKAGE UPDATE"), UseMnemonic = false, AutoSize = true, Font = sectionFont, ForeColor = palette.Accent, Margin = new(0, 0, 0, 4) };
        localTable.Controls.Add(h2, 0, 0); localTable.SetColumnSpan(h2, 2);
        localTable.Controls.Add(new Label { Text = Strings.T("Select a downloaded NetSwitch ZIP or EXE file to update in-place and restart automatically."), UseMnemonic = false, Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Font = descFont, ForeColor = palette.TextSecondary, Margin = new(0, 0, 8, 0) }, 0, 1);
        localFileButton.ApplyTheme(palette);
        localFileButton.Click += async (_, _) => await PickLocalPackageAsync();
        localTable.Controls.Add(localFileButton, 1, 1);
        localCard.Controls.Add(localTable);
        root.Controls.Add(localCard, 0, 2);

        // Card 3: Status, Progress & Release Notes
        var statusCard = new CardPanel { Dock = DockStyle.Fill, Padding = new(14, 10, 14, 10), Margin = new(0, 0, 0, 8) };
        statusCard.ApplyTheme(palette);
        var statusTable = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = palette.Surface };
        statusTable.ColumnStyles.Add(new(SizeType.Percent, 100));
        statusTable.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 24)));
        statusTable.RowStyles.Add(new(SizeType.Absolute, ThemePalette.Scale(this, 14)));
        statusTable.RowStyles.Add(new(SizeType.Percent, 100));

        statusLabel.Font = boldFont;
        statusLabel.ForeColor = palette.TextSecondary;
        statusLabel.Text = Strings.T("Enter a GitHub repo (owner/repo), manifest URL, or use 'Install from Local ZIP / EXE…' below.");
        statusLabel.Margin = new(0, 0, 0, 4);
        statusTable.Controls.Add(statusLabel, 0, 0);

        progressBar.Margin = new(0, 2, 0, 6);
        statusTable.Controls.Add(progressBar, 0, 1);

        notesBox.BackColor = palette.SurfaceAlt;
        notesBox.ForeColor = palette.TextPrimary;
        notesBox.Font = descFont;
        statusTable.Controls.Add(notesBox, 0, 2);
        statusCard.Controls.Add(statusTable);
        root.Controls.Add(statusCard, 0, 3);

        // Footer
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new(0, 6, 0, 0), Margin = new(0) };
        var closeBtn = new RoundedButton { Text = Strings.T("Close"), DialogResult = DialogResult.Cancel };
        closeBtn.ApplyTheme(palette);
        closeBtn.Margin = new(8, 0, 0, 0);
        installButton.ApplyTheme(palette);
        installButton.Click += async (_, _) => await InstallOrDownloadAsync();
        footer.Controls.AddRange([closeBtn, installButton]);
        CancelButton = closeBtn;
        root.Controls.Add(footer, 0, 4);
    }

    private void SavePrefs() => onSaveUpdatePrefs(sourceBox.Text.Trim(), autoCheckSwitch.Checked, autoInstallSwitch.Checked);

    private async Task CheckOnlineAsync()
    {
        SavePrefs();
        cts?.Cancel();
        cts?.Dispose();
        cts = new CancellationTokenSource();
        checkButton.Enabled = false;
        localFileButton.Enabled = false;
        installButton.Enabled = false;
        stagedUpdate = null;
        pendingRelease = null;
        statusLabel.ForeColor = palette.TextSecondary;
        statusLabel.Text = Strings.T("Checking for updates…");

        try
        {
            var result = await AppUpdater.CheckForUpdateAsync(sourceBox.Text.Trim(), cts.Token);
            pendingRelease = result.Release;
            statusLabel.ForeColor = result.UpdateAvailable ? palette.Success : palette.TextSecondary;
            statusLabel.Text = result.Message;
            if (result.Release is not null)
            {
                notesBox.Text = !string.IsNullOrWhiteSpace(result.Release.Notes)
                    ? result.Release.Notes
                    : $"v{result.Release.Version}  •  {result.Release.FileName ?? result.Release.DownloadUrl}";
            }
            if (result.UpdateAvailable && result.Release is not null)
            {
                installButton.Text = Strings.T(result.Release.IsLocalFile ? "Install & Restart" : "Download & Install");
                installButton.Enabled = true;
            }
        }
        catch (Exception ex)
        {
            statusLabel.ForeColor = palette.Danger;
            statusLabel.Text = ex.Message;
        }
        finally
        {
            checkButton.Enabled = true;
            localFileButton.Enabled = true;
        }
    }

    private async Task PickLocalPackageAsync()
    {
        using var ofd = new OpenFileDialog
        {
            Title = Strings.T("Install from Local ZIP / EXE…"),
            Filter = "NetSwitch Update (*.zip;*.exe)|*.zip;*.exe"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        cts?.Cancel();
        cts?.Dispose();
        cts = new CancellationTokenSource();
        checkButton.Enabled = false;
        localFileButton.Enabled = false;
        installButton.Enabled = false;
        statusLabel.ForeColor = palette.TextSecondary;
        statusLabel.Text = Strings.T("Staging local update package…");

        try
        {
            stagedUpdate = await AppUpdater.StageFromLocalFileAsync(ofd.FileName, cts.Token);
            pendingRelease = null;
            statusLabel.ForeColor = palette.Success;
            statusLabel.Text = Strings.F("Ready to install v{0}. Click 'Install & Restart' to apply.", stagedUpdate.Version);
            notesBox.Text = $"Local package: {stagedUpdate.SourceSummary}\r\nVersion: v{stagedUpdate.Version}\r\nStaged: {stagedUpdate.StagedExePath}";
            installButton.Text = Strings.T("Install & Restart");
            installButton.Enabled = true;
        }
        catch (Exception ex)
        {
            statusLabel.ForeColor = palette.Danger;
            statusLabel.Text = ex.Message;
        }
        finally
        {
            checkButton.Enabled = true;
            localFileButton.Enabled = true;
        }
    }

    private async Task InstallOrDownloadAsync()
    {
        if (stagedUpdate is null && pendingRelease is null) return;
        SavePrefs();
        checkButton.Enabled = false;
        localFileButton.Enabled = false;
        installButton.Enabled = false;
        cts?.Cancel();
        cts?.Dispose();
        cts = new CancellationTokenSource();

        try
        {
            if (stagedUpdate is null && pendingRelease is not null)
            {
                progressBar.Visible = true;
                progressBar.Value = 0;
                var progress = new Progress<double>(pct =>
                {
                    if (IsDisposed) return;
                    progressBar.Value = Math.Clamp((int)Math.Round(pct), 0, 100);
                    statusLabel.Text = Strings.F("Downloading update… {0}%", progressBar.Value);
                });
                stagedUpdate = await AppUpdater.StageFromReleaseAsync(pendingRelease, progress, cts.Token);
                progressBar.Value = 100;
            }

            if (stagedUpdate is not null)
            {
                statusLabel.ForeColor = palette.Success;
                statusLabel.Text = Strings.T("Applying update and restarting NetSwitch…");
                var exePath = stagedUpdate.StagedExePath;
                DialogResult = DialogResult.OK;
                Close();
                onApplyAndRestart(exePath);
            }
        }
        catch (Exception ex)
        {
            progressBar.Visible = false;
            statusLabel.ForeColor = palette.Danger;
            statusLabel.Text = ex.Message;
            checkButton.Enabled = true;
            localFileButton.Enabled = true;
            installButton.Enabled = true;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SavePrefs();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            cts?.Cancel();
            cts?.Dispose();
            dialogIcon?.Dispose();
            titleFont.Dispose();
            sectionFont.Dispose();
            descFont.Dispose();
            boldFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
