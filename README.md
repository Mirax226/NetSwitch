# NetSwitch

NetSwitch is a portable, zero-dependency Windows network monitor and automatic multi-WAN failover utility built on .NET 10, Windows Forms, Windows IP Helper, and Winsock. It supports **Smart Auto**, **Priority**, and **Manual** modes, plus **Proxy/TUN (FlClash / Mihomo)** egress management. The self-contained x64 release includes its runtime and runs on any Windows 10/11 x64 PC without installing .NET.

## Key Features (v1.2.0)

- **Automatic Multi-WAN Failover**: Supports Smart Auto (score-based with hysteresis & cooldown), Priority (ordered preference with automatic recovery), and Manual override.
- **Proxy / TUN Overlay Compatible**: Manages Windows `InterfaceMetric` and `RouteMetric` transactionally with full journaled rollback so proxy cores (FlClash, Mihomo, split-route TUN) follow the selected physical uplink without modifying proxy configs or restarting the proxy.
- **Modern Responsive Fluent UI**: Native Windows 11 Dark & Light title bars, DPI-aware scaling (100%–175%), responsive compact/wide KPI cards, live latency sparkline, vector adapter icons, and flicker-free table updates.
- **Human-Friendly Settings & Portable Config**: One-click tuning presets (*Balanced*, *Fast Failover*, *Ultra-Stable*, *Low Data*), visual HTTPS Test Destinations editor, and **Export / Import** for sharing configurations across devices.
- **Built-in Diagnostics & Health Inspector**: Live per-endpoint HTTPS/TCP/DNS probe details, Windows routing table viewer, automated anomaly detection (flapping, tight timeouts, shared gateways, link-local IPv6, overlay status), and one-click **Apply Recommended Fixes**.
- **Practical Controls**: On-demand Speed Test (`Test Speed`), System Tray **Switch To** quick menu, desktop switch notifications, and keyboard shortcuts (`F5`, `Ctrl+D`, `Ctrl+H`, `Ctrl+,`, `Alt+Up/Down`).

## Run

Open `NetSwitch.exe`. The app starts in monitoring mode. Click **Enable Switching** and approve Windows UAC to let NetSwitch manage Windows routing metrics in the current session. **Restore Defaults** restores all saved route and interface metrics and disables switching. Closing the window minimizes NetSwitch to the notification area; choose **Exit** in the tray menu to restore routing changes and exit.

See [USER_GUIDE.md](USER_GUIDE.md) for detailed mode behavior, presets, diagnostics, proxy compatibility, and emergency recovery, and [CHANGELOG.md](CHANGELOG.md) for release history.

## Build, Test & Package

Use the .NET 10 SDK on Windows (zero third-party NuGet dependencies). Run the all-in-one release script:

```powershell
.\Build-Release.ps1
# Or also copy the ready-to-use portable folder & ZIP to your Desktop:
.\Build-Release.ps1 -CopyToDesktop
```

Or run individual steps manually:

```powershell
dotnet run --project Tests -c Release
dotnet run --project WindowsTests -c Release
dotnet publish App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=none -p:DebugSymbols=false -o artifacts/release
```

### Project Layout

- `Core/` — Quality scoring window, switch policy & presets, transactional route/interface journal, and automated diagnostics analyzer.
- `App/` — Fluent Windows Forms UI, DPI-aware custom controls, Diagnostics/Settings/History dialogs, Winsock-pinned probes, and Windows IP Helper route integration.
- `Tests/` — Dependency-free automated core acceptance checks (`41 PASS`).
- `WindowsTests/` — Live Windows loopback socket constraint checks, proxy-bypass TLS checks, and UI/dialog checks (`10 PASS`).
- `Build-Release.ps1` — Automated test, publish, portable staging, ZIP packaging, SHA-256 checksums, and `--diagnose` smoke verification.
- `Restore-Network.cmd` / `Restore-Network.ps1` — Standalone emergency recovery tool using the saved routing journal.

## CLI Diagnostics & Soak Testing

For a read-only native diagnostic report (includes `Findings`, per-endpoint `Checks`, and `Routes`):

```powershell
Start-Process .\artifacts\release\NetSwitch.exe -ArgumentList '--diagnose','C:\Temp\netswitch-diagnostic.json' -Wait
```

For a non-elevated soak test of the dashboard, tray, and monitoring loop (close any active NetSwitch instance first):

```powershell
Start-Process .\artifacts\release\NetSwitch.exe -ArgumentList '--soak','C:\Temp\netswitch-soak.json','1800' -Wait
```
