# NetSwitch

**NetSwitch** is a portable, zero-dependency Windows 10/11 Multi-WAN network monitor, automatic failover manager, Multi-WAN download accelerator, and network intelligence suite built with **.NET 10**, **Windows Forms**, **Windows IP Helper**, and **Winsock**.

The self-contained `win-x64` release bundles its own runtime — **no .NET installation required** on any Windows 10/11 x64 PC or Microsoft Surface.

## Download

- **GitHub Releases**: [Latest Release (`Mirax226/NetSwitch`)](https://github.com/Mirax226/NetSwitch/releases/latest) — includes `NetSwitch-*-win-x64.zip` and `SHA256SUMS.txt`.
- **Google Drive Mirror**: [NetSwitch Releases Folder](https://drive.google.com/drive/folders/1ZQqI_LxjuJwaYAlyf1PHuZuI_WaOLH7N)
- **Built-In Dual-Source Auto-Updates**: NetSwitch checks **both Google Drive and GitHub Releases** with automatic failover, verifies `SHA-256` checksums, and updates itself in-place with a non-focus-stealing 10-second countdown toast (with one-click postpone).

## Key Features (v2.4.1)

- **Automatic Multi-WAN Failover**: Supports **Smart Auto** (score-based with hysteresis & cooldown), **Priority** (ordered preference with automatic recovery), and **Manual** override, plus **Scheduled Internet Switching** (`Ctrl+L`) for time-of-day or nightly packages.
- **Proxy / TUN Overlay Compatible**: Manages Windows `InterfaceMetric` and `RouteMetric` transactionally with full journaled rollback so proxy cores (**FlClash**, **Mihomo**, split-route TUN) follow the selected physical uplink without editing proxy configs or restarting the proxy.
- **Multi-WAN Bonded Download Manager (`Ctrl+J`, Plexo Engine)**: Combines all active physical connections (Ethernet, Wi-Fi, USB tethering, Mobile) simultaneously using parallel HTTP `Range` blocks, faster-NIC work stealing, pause/resume across restarts, Slow Mode, and smart clipboard link suggestions.
- **Unified Insights & Network Tools (`Ctrl+I`)**: Per-application traffic reports (Today / 7d / 30d / All Time, per-network or all networks), 24-hour uptime timeline, **Gateway vs ISP** ping separation, **Captive Portal** detection, live **DNS Benchmark** & one-click DNS apply, **Bufferbloat** grading (`A+`–`F`), and TCP/MTU quality optimizer.
- **Flagship Fluent UI & Microsoft Surface Optimization**: Razor-sharp vector adapter icon kit (concentric 3-wave Wi-Fi, RJ-45 Ethernet, 4-bar 5G, vertical USB trident) inside glowing glass squircle tiles, animated circular Hero quality score gauge ring, live latency sparkline with floating pill badge, Dark/Light themes, **100% English & Persian (`فارسی`) localization**, HiDPI (100%–200%+) touch-friendly menus, auto-fitting tabs, and non-focus-stealing resizable/draggable popups.
- **Effortless Connection Naming (`F2`) & Custom Disconnect Audio**: Assign friendly names to any adapter across all screens, and customize disconnect alert sounds (5 synthesized PCM tones + Custom `.wav`) with volume control (`0–100%`).

## Quick Start

1. Extract `NetSwitch-*-win-x64.zip` and run `NetSwitch.exe`.
2. NetSwitch starts safely in **Monitoring Only** mode. Click **Enable Switching** and approve Windows UAC to allow transactional Windows routing metric management.
3. Click **Restore** (or **Restore Original Settings** in the tray menu) anytime to restore all original Windows route & interface metrics.
4. Closing the window minimizes NetSwitch to the system tray; click the tray icon for the Windows 11 **Quick Panel** or choose **Exit** to restore routing and quit.

See [USER_GUIDE.md](USER_GUIDE.md) for detailed guides and [CHANGELOG.md](CHANGELOG.md) for full release history.

## Build, Test & Release

Requires the **.NET 10 SDK** on Windows (zero third-party NuGet dependencies):

```powershell
# Run all Core + Windows/UI tests, build self-contained single-file EXE, package ZIP & SHA256SUMS:
.\Build-Release.ps1 -CopyToDesktop

# Publish release ZIP + SHA256SUMS to GitHub Releases (with live anonymous verification):
.\Publish-GitHubRelease.ps1 -ZipPath "$env:USERPROFILE\Desktop\NetSwitch-2.4.1-win-x64.zip" -Version "2.4.1"

# Publish release ZIP + manifest to Google Drive (with live anonymous verification):
.\Publish-DriveRelease.ps1 -ZipPath "$env:USERPROFILE\Desktop\NetSwitch-2.4.1-win-x64.zip" -Version "2.4.1"
```

### Project Layout

- `Core/` — Quality scoring window, switch policy & presets, transactional route/interface journal, analytics/uptime/DNS catalog, schedule evaluator, multi-WAN block planner, localization, and dual-source updater parser.
- `App/` — Fluent Windows Forms UI, custom vector icon system, DPI-aware controls, Dashboard, TrayFlyout, Multi-WAN Download Manager, Insights, Diagnostics, Settings, Schedules, and self-updater.
- `Tests/` — Dependency-free automated core acceptance suite (`66 PASS`).
- `WindowsTests/` — Live Windows Winsock binding checks, proxy-bypass TLS checks, Persian/UI/popup/updater verification (`17 PASS`).
- `Build-Release.ps1` — Full test, publish, staging, ZIP packaging, SHA-256, and `--diagnose` pipeline.
- `Publish-GitHubRelease.ps1` / `Publish-DriveRelease.ps1` — Dual-host release publishers with anonymous E2E verification.
- `Restore-Network.cmd` / `Restore-Network.ps1` — Standalone emergency recovery tool using the saved routing journal.
