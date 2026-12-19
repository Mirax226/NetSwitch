# Changelog

## v2.4.4 — 2026-12-19

### Fix Online Update Self-Deletion, Windows Reboot Auto-Start, and Hide Disconnected Connections
- **Fixed Online Update `download.zip` Not Found Bug (`App/AppUpdater.cs`)**:
  - `StageFromReleaseAsync` now downloads the update archive to `updates/` (outside `updates/staging/`), preventing `StageFromLocalFileAsync` from deleting the downloaded file before extracting it. Added a defensive guard in `StageFromLocalFileAsync` as well.
- **Fixed Windows Reboot Auto-Start (`App/SystemIntegration.cs`, `App/Preferences.cs`, `App/Dashboard.cs`)**:
  - Replaced plain `schtasks /Create` with full Task Scheduler XML (`BuildTaskXml`) setting `DisallowStartIfOnBatteries=false`, `StopIfGoingOnBatteries=false`, `ExecutionTimeLimit=PT0S`, `StartWhenAvailable=true`, and `RunLevel=HighestAvailable`, so NetSwitch reliably starts on Surface/laptop battery and after reboots.
  - Eliminated single-instance mutex races between `HKCU\Run` and the elevated scheduled task, auto-refreshed `HKCU\Run` paths when `NetSwitch.exe` moves to a new folder, and upgraded pending elevated tasks automatically once elevated.
- **Show Only Connected Adapters (`App/Dashboard.cs`, `App/TrayFlyout.cs`)**:
  - Filtered both the main Dashboard grid and Tray Quick Panel to display only connections currently connected to the PC (`Adapter.Up || Active`), hiding disconnected/unplugged interfaces cleanly.

## v2.4.3 — 2026-12-18

### Software Update Dialog UI Polish & Layout Fix
- **Fixed `UpdateDialog` Layout & Progress Card (`App/UpdateDialog.cs`)**:
  - Increased dialog vertical budget (`720 × 650`) and enforced a `140dp` minimum height on the status/progress/release-notes card so `"Downloading update…"` and release notes are never squished or clipped.
  - Aligned both update toggle switches (`Margin.Left = 0`), centered the URL input vertically against the `Check for Updates` button, and cleared initial glaring text selection on open.
  - Upgraded **Quick Mirror** selectors (`Google Drive` & `GitHub`) into compact active-highlighted pill chips, and replaced the legacy Windows progress bar with a custom rounded Fluent cyan-to-accent progress bar.

## v2.4.2 — 2026-12-18

### Fix `Recovery Pending` Deadlock on Disconnected / Unplugged / Externally Changed Adapters
- **Offline Interface Restoration (`Core/Routing.cs`, `App/WindowsNetwork.cs`)**:
  - Added `IRouteStore.ReadInterface` backed by Windows `GetIpInterfaceEntry` so offline Wi-Fi or USB adapters that still exist in Windows cleanly restore their original `InterfaceMetric` / `AutomaticMetric` even when their default route has disappeared.
  - Transient default routes or physically unplugged USB adapters that no longer exist in Windows no longer block `Restore` or trap NetSwitch in `Recovery Pending`.
- **Interactive External-Change Escape Hatch (`Core/Routing.cs`, `App/Dashboard.cs`, `Restore-Network.ps1`)**:
  - Added `RouteTransaction.RestoreBestEffort()` and an interactive localized confirmation dialog when clicking **Restore** or **Enable Switching** after an external tool modifies a live route metric — restoring all unchanged entries, preserving the external setting, and clearing `Recovery Pending` cleanly without deadlocking.

## v2.4.1 — 2026-12-17

### Dual-Source Automatic Updates (GitHub Releases + Google Drive) & Public GitHub Repository
- **Dual-Source Update Failover (`Core/Updater.cs`, `App/AppUpdater.cs`, `App/UpdateDialog.cs`)**:
  - Added automatic failover between **Google Drive** and **GitHub Releases (`Mirax226/NetSwitch`)**: if one update host is unreachable, throttled, or behind, NetSwitch seamlessly checks the backup mirror automatically.
  - Added one-click **Quick Mirror** selector buttons (`Google Drive` and `GitHub (Mirax226/NetSwitch)`) inside the Software Update dialog.
- **GitHub Releases Publisher (`Publish-GitHubRelease.ps1`) & Updated Documentation (`README.md`)**:
  - Published the complete NetSwitch source code and self-contained release binaries to [`Mirax226/NetSwitch`](https://github.com/Mirax226/NetSwitch) with SHA-256 verification (`SHA256SUMS.txt`).

## v2.4.0 — 2026-12-17

### Flagship UI & Icon System Overhaul + Microsoft Surface HiDPI & Touch Optimization
- **Razor-Sharp Vector Icon System & Glowing Glass Squircle Tiles (`App/UiControls.cs`)**:
  - Redesigned the **Wi-Fi** glyph with 3 mathematically concentric circular arcs centered on the exact dot center (`PixelOffsetMode.HighQuality` + round caps + subtle dark-mode glow), eliminating oval distortion and pixel blur.
  - Upgraded **Ethernet** (authentic RJ-45 silhouette with latch notch & 5 pins), **Mobile Broadband** (4 ascending rounded pill bars), and **USB Tethering** (sleek vertical USB trident).
  - Introduced `UiDraw.DrawAdapterTile` with distinct semantic glass squircle tiles (Emerald Wi-Fi, Electric Blue Ethernet, Violet Cellular, Cyan USB) across the Hero Card, Dashboard Connections Grid, and Tray Quick Panel.
- **Flagship Hero Quality Gauge Ring & Live Latency Pill (`App/UiControls.cs`)**:
  - Replaced the flat Hero score text with an animated **circular quality score gauge ring** displaying the score and localized health label, paired with a subtle ambient radial wash behind the `46dp` hero icon tile.
  - Enhanced `LatencySparkline` with a cyan-to-blue gradient wave and a live floating latency pill badge anchored near the latest sample.
- **Microsoft Surface HiDPI & Touch Optimization (`App/ThemePalette.cs`, `App/Dashboard.cs`, `App/TrayFlyout.cs`, `App/UiControls.cs`)**:
  - Scaled all `ContextMenuStrip` padding, hover pills, and vector checkmarks by `DeviceDpi` with generous `34–38dp` touch-friendly menu rows.
  - Consolidated secondary Dashboard utilities into a clean **`Tools ▾` (`ابزارها ▾`)** menu and grouped the tray context menu (`Switching Mode ▸`, `Tools & More ▸`) so menus and headers never overflow on 3:2 Surface screens at 150%/200% DPI or in Persian.
  - Made `FluentTabControl` tabs dynamically auto-fit dialog width (`40dp` tall) so 4-tab Settings and 5-tab Insights never trigger horizontal tab scroll arrows, clamped `TrayFlyout` to working-area bounds, and increased button/segmented/toggle/grid-row heights for effortless touch interaction.

## v2.3.1 — 2026-12-17

### Google Drive Update Hosting & Automatic Self-Updates
- **Built-In Google Drive Update Source (`Core/Updater.cs`, `App/AppUpdater.cs`, `Core/Policy.cs`)**:
  - Baked a permanent public Google Drive manifest (`netswitch-update.json`) as NetSwitch's default update endpoint (`UpdateSourceParser.DefaultUpdateSourceUrl`), so every future release automatically notifies existing installations without manual configuration.
  - Added full **Google Drive direct-download** support: converts Drive share/view/open links into direct download endpoints (`drive.usercontent.google.com/download?...&confirm=t`), uses cookie-enabled HTTP redirection, handles Google Drive's large-file virus-scan confirmation HTML form automatically, and strips UTF-8 BOMs from JSON manifests.
- **True Automatic Updates (`App/Dashboard.cs`, `App/SwitchToast.cs`, `App/UpdateDialog.cs`, `App/SettingsDialog.cs`)**:
  - Added **`AutoInstallUpdatesEnabled`** (default ON) with startup check + periodic 6-hour background polling.
  - When a new version is detected (and no Multi-WAN download is active and Quiet Mode is off), NetSwitch downloads & verifies the update in the background, then shows a non-focus-stealing **10-second countdown toast** (`Update vX.Y.Z ready to install` / `Later (10s)`) so users can postpone with one click or let NetSwitch swap and restart seamlessly.
- **One-Command Release Publisher (`Publish-DriveRelease.ps1`)**:
  - Added a reusable script to upload new release ZIPs to Google Drive, share them publicly, compute SHA-256, and update the permanent manifest in-place.

## v2.3.0 — 2026-12-17

### Built-In In-App Self-Updater, Scheduled Internet Switching, and Effortless Connection Naming
- **In-App Self-Updater (`Core/Updater.cs`, `App/AppUpdater.cs`, `App/UpdateDialog.cs`)**:
  - Update NetSwitch directly from inside the app without manually replacing files: supports **GitHub Releases** (`owner/repo` or URL), **Custom JSON Manifest URLs**, **Local/Shared Folders**, and one-click **Install from Local ZIP / EXE…**.
  - Downloads with live progress, verifies optional **SHA-256** checksums and PE executable headers, backs up the current binary (`.bak` with automatic rollback on failure), swaps in-place, and relaunches seamlessly via `--handoff`.
  - Optional background update check on startup (`AutoCheckUpdatesEnabled`), clickable version badge (`v2.3`) in Dashboard header, Tray menu shortcut, and Settings button.
- **Scheduled Internet Switching (`Core/Schedule.cs`, `App/ScheduleDialog.cs`, `Ctrl+L`)**:
  - Create time-based switching rules (e.g. **02:00 → 07:00** nightly packages, overnight windows like **23:00 → 07:00**, or one-time daily triggers like **At 02:00**) with day-of-week selection (*Every Day / Weekdays / Weekends / individual days*) and optional automatic fallback if the scheduled connection goes offline.
  - Includes a one-click **`+ Nightly (02:00–07:00)`** quick preset, live **Active Now** status badges, and an active schedule pill in the Dashboard header.
- **Effortless Custom Connection Naming (`App/ConnectionNamesDialog.cs`, `F2`)**:
  - Added a dedicated **`Rename` (`تغییر نام`)** button right in the Dashboard bottom bar (`F2` shortcut) plus a unified **Connection Names** manager dialog (`Settings → Connection Names…` and Tray menu) to assign friendly custom names (e.g., *Home Fiber*, *Irancell Nightly*) that appear everywhere across Dashboard, Schedules, Tray Flyout, Mini Widget, Download Manager, and Toasts.

## v2.2.0 — 2026-12-17

### Complete Persian Localization, Configurable Disconnect Sound & Volume, Resizable/Repositionable Non-Focus-Stealing Popups, and Bug Fixes
- **100% Complete Persian (`فارسی`) Localization (`Core/Localization.cs`, all Forms & Controls)**: Translated every screen, tab, column header, badge, hero metric, latency chart, alert banner, tray menu, tray flyout, mini widget, toast popup, Settings dialog (4 tabs), Insights dialog (5 tabs), Diagnostics dialog, History dialog, and Multi-WAN Download Manager. Canonical keys are preserved internally so badge colors and DNS/category filters stay accurate in Persian.
- **Configurable Disconnect Sound & Adjustable Volume (`App/SystemIntegration.cs`, `App/SettingsDialog.cs`, `App/Dashboard.cs`)**:
  - Choose from 5 built-in synthesized PCM alert tones (*Soft Chime*, *Double Beep*, *Alert Pulse*, *Radar Ping*, *Urgent Tone*), pick your own **Custom `.wav` file**, or mute disconnect alerts independently (*Silent / None*).
  - Adjust master alert **Volume (`0–100%`)** with a new custom **`FluentSlider`** control and live **Test Sound** button; custom 16-bit PCM WAV files are smoothly volume-scaled in memory.
  - Now triggers disconnect audio immediately when the active connection drops (not only when all adapters go offline), with 3-second debounce to prevent duplicate chimes during emergency failover.
- **Non-Focus-Stealing, Repositionable & Resizable Popups (`App/SwitchToast.cs`, `App/DownloadSuggestToast.cs`, `App/MiniWidget.cs`)**:
  - Hardened `SwitchToast`, `DownloadSuggestToast`, and `MiniWidget` with Win32 `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST`, `ShowWithoutActivation => true`, `WM_MOUSEACTIVATE -> MA_NOACTIVATE`, and `SetWindowPos(..., SWP_NOACTIVATE | SWP_SHOWWINDOW)` so popups and widgets **never steal focus** from games, browsers, or active apps.
  - Added configurable **Popup Position** (*Bottom-Right*, *Bottom-Left*, *Top-Right*, *Top-Left*, *Top-Center*, *Bottom-Center*, or *Custom*), **Popup Size** (*Compact / Medium / Large* + fine `80–150%` scale slider), direct **drag-to-move** with automatic custom position saving, hover/drag countdown pause, non-overlapping dual-toast offset, and an interactive **Preview Popup** button in Settings.
- **Stability & Bug Fixes**:
  - Fixed GDI `Font` leaks in `SettingsDialog`, `HistoryDialog`, `DiagnosticsDialog`, and `Dashboard`, plus control disposal leaks in `DownloadManagerDialog` bonding chips and `InsightsDialog` uptime cards.
  - Fixed `Dashboard.Open()` preserving maximized window state when restoring from tray, and live Theme/Language sync to an already-open `DownloadManagerDialog`.
  - Fixed `MultiWanDownloadManager` persisting `Slow Mode` to settings and retrying `.netswitch.part` file deletion cleanly after cancelling an active download.

## v2.1.0 — 2026-12-17

### Multi-WAN Bonded Download Accelerator (Plexo Engine) & Download Manager
- **Multi-WAN Bandwidth Aggregation Engine (`Core/DownloadPlanner.cs`, `App/MultiWanDownloader.cs`)**: Combines all active physical network connections (Ethernet, Wi-Fi, USB tethering, Mobile, or System/Proxy) simultaneously using parallel HTTP `Range` blocks (`1–8 MiB`), direct random-access disk writes (`RandomAccess.WriteAsync`), automatic faster-NIC work-stealing, speculative tail racing on slow trailing blocks, Pause/Resume across restarts, expired URL replacement, global speed limiting, and **Slow Mode** (`1.5 MB/s` cap for calls/gaming).
- **Flagship Minimalist Download Manager (`App/DownloadManagerDialog.cs`, `Ctrl+J`)**: Features a live combined-speed pill, interactive color-coded **Multi-WAN Bonding Network Chips** (click any adapter to include/exclude), custom-painted **Multi-Network Segmented Chunk Progress Map** in every row, status/category/search filters, per-adapter live speed breakdown, `NewDownloadDialog` with live URL header probing, and `Batch Add` multi-URL queueing.
- **Smart Clipboard Download Suggestion (`App/DownloadCatcher.cs`, `App/DownloadSuggestToast.cs`)**: Zero-CPU Win32 clipboard listener (`WM_CLIPBOARDUPDATE`) detects copied downloadable file links (`.zip`, `.exe`, `.iso`, `.mp4`, GitHub releases, etc.) and pops a sleek **Fast Download / Options** suggestion toast.
- **Full Enable/Disable Controls (`Settings → Features & Automation`)**: Both **Multi-WAN Download Manager** and **Smart Download Link Suggestions** have dedicated ON/OFF toggles (enabled by default) along with customizable streams per network, concurrency, speed limit, default folder, and excluded domains.

## v2.0.0 — 2026-12-17

### Complete Network Intelligence, Insights & Automation Suite
- **Unified Insights & Network Tools Hub (`App/InsightsDialog.cs`, `Ctrl+I`)**:
  - **Per-Application Usage & Historical Data (`Core/Analytics.cs`, `App/ProcessTraffic.cs`)**: Zero-driver per-app traffic attribution persisted across **Today / 7 Days / 30 Days / All Time** and filterable by **All Networks** or any individual adapter, plus configurable **Background Traffic Spike Alerts**.
  - **24-Hour Uptime & Health Timeline (`UptimeTracker`, `UptimeTimelineBar`)**: Status-page style 24h uptime bar, outage counter, **Gateway vs ISP** router ping separation, **Captive Portal** detection with one-click sign-in banner, and **Proxy / TUN Egress Health** monitoring.
  - **Per-Adapter DNS Benchmark & Switcher (`Core/DnsCatalog.cs`, `App/NetworkTools.cs`)**: Benchmark categorized DNS providers (*General*, *Ad-Blocking*, *Gaming / Bypass*: Cloudflare, Google, Quad9, OpenDNS, AdGuard, Shecan, Electro, Radar, Begzar) directly bound to any physical adapter, apply with one click, reset to DHCP, or flush DNS cache.
  - **Side-by-Side ISP Compare, Bufferbloat Grading (`A+..F`) & Custom Watchlist**: Compare idle vs loaded latency (Bufferbloat), download speed, DNS speed, and custom user watchlist hosts across all connections simultaneously.
  - **Safe Windows Network Quality Optimizer & Visual Hop Inspector**: Audits TCP Auto-Tuning, Path MTU, DNS speed, and DNS cache with reversible journal rollback (`Restore Windows Defaults`), visual progressive Hop Tracer (`PC → Router → ISP → Target`), and one-click **HTML / Print-to-PDF Network Quality Report** export (`Core/ReportExport.cs`).
- **Interactive Undo Switch Toast (`App/SwitchToast.cs`)**: Switches immediately and displays a sleek 10-second (customizable `3–60s`) corner toast with a live countdown bar and one-click **Undo** button to switch right back.
- **Full Automation, Hotkeys, Localization & Widget Polish (`App/SystemIntegration.cs`, `Core/Localization.cs`)**:
  - Seamless **Administrator Startup Task** (no UAC prompt on Windows login), configurable **Global Hotkey** (`Ctrl+Alt+N`), **Switch Hooks** (custom command/script on switch), toggleable **Location Profiles** (SSID/Gateway matching), **Subtle Sound Cues**, **Quiet / Focus Mode** in Tray Flyout, **Magnetic Edge Snap + Fullscreen Auto-Hide** for Mini Widget, and **English / فارسی** UI language support.
- **Modern Settings Overhaul (`App/SettingsDialog.cs`, `FluentStepper`)**:
  - Replaced legacy Win32 `NumericUpDown` boxes with custom rounded **`FluentStepper`** controls (`−  5 s  +` with range bar, mouse-wheel, and inline edit), fixed `&` mnemonic underscore rendering in section titles, added selectable dual **Tray Icon Styles** (*Brand + Dot* vs *Status Color* dynamic background), and added a dedicated **Features & Automation** tab where every feature can be toggled ON/OFF (default ON) and customized.

## v1.5.0 — 2026-12-17

### Minimalist Linear / Fluent Visual Redesign
- **Unified Single-Row Top Bar**: Merged the former two-row header and switching control strip into one calm, quiet top bar using borderless `Ghost` utility controls (`↻`, `Pause`, `Widget`, `Diagnostics`, `History`, `Settings`) and a single contextual primary CTA (`Enable Switching` → `Restore`), adapting gracefully on compact displays (`< 1100px`).
- **2-Card Hero Row (`HeroSummaryCard` + `LatencySparkline`)**: Replaced 4 separate boxed KPI cards with one cohesive `HeroSummaryCard` featuring an adapter icon chip, active connection name/subtitle, animated `Score / 100` progress bar, and 4 borderless hairline-separated inline KPIs (`LATENCY`, `PROBE LOSS`, `SPEED`, `TRAFFIC`) paired beside the live latency chart.
- **Zero-Truncation Table Typography**: Added breathable `52px` DPI-scaled rows, concise adapter type labels (`Ethernet`, `Wi-Fi`, `USB`, `Mobile`), and a custom-painted 2-line `Traffic` cell (`↓ RX` / `↑ TX`) so no values truncate even on compact windows.
- **Minimal Bottom Strip & Refined Palettes**: Replaced the 8-button adapter toolbar and boxed footer card with a clean 5-control action strip (`↑`, `↓`, `Use Manually`, `Inspect`, `More ▾`) plus a quiet borderless status line, paired with refined dark (`#0C111C`) and light (`#F6F8FC`) palettes, softer hairline borders, and `Ghost` buttons in `TrayFlyout`.

## v1.4.0 — 2026-12-17

### Practical New Features
- **Live Real-Time Traffic & Bandwidth Monitor (`Core/Traffic.cs`)**: Displays per-adapter live `↓ Download / ↑ Upload` speeds in the main table, active session volume (`Used: MB/GB`) in KPI cards and Diagnostics, and live traffic in the Tray Flyout using zero-overhead OS interface byte counters.
- **Per-Adapter Session Data Cap Guard (`DataCapMb`)**: Right-click any adapter → **Set Data Cap (MB)…** to track metered mobile/USB links; warns at 80% / 100% and automatically pauses periodic speed tests once exceeded.
- **Public Exit IP & Country Inspector (`Check Public IP`)**: Compare both your **Direct physical adapter Public IP** and your **Active System / Proxy Public IP** (with country & Cloudflare edge colo) from Diagnostics or the grid right-click menu.
- **Floating Mini Status Widget (`App/MiniWidget.cs`)**: Sleek, draggable, always-on-top glass desktop pill (`Ctrl+M` or Tray → **Floating Mini Widget**) showing live status dot, active connection, latency, and `↓ / ↑` traffic with position persistence.
- **One-Click Switch to Next Best (`Ctrl+N`) & CSV History Export**: Cycle directly to the highest-scoring healthy backup connection from Dashboard, Mini Widget, or Tray, and export Switch History as RFC-4180 CSV from `HistoryDialog`.

## v1.3.1 — 2026-12-17

### Second-Pass Audit Fixes & Polish
- **Single-Instance Bring-to-Front**: Launching `NetSwitch.exe` while already running in the tray now wakes and focuses the running Dashboard (even across UAC elevation via `RegisterWindowMessage` + `ChangeWindowMessageFilterEx`) instead of showing an error popup.
- **Resource & Delegate Leak Elimination**: Eliminated GDI `Font` and `HandleCreated` delegate accumulation in `ThemePalette.StyleMenu` / `StyleItems` and added explicit disposal + signature change detection in `Dashboard.RebuildTraySwitchMenu()`.
- **TrayFlyout Polish**: Fixed the Windows tray click-outside re-open glitch (250 ms deactivate debounce), added mouse-wheel scrolling + slim scrollbar for systems with 4+ physical adapters, added hover `"Switch →"` / `"Open ↗"` cues, and added `"Open Quick Panel"` to the tray right-click menu.
- **Animation Resume Fix**: Ensured `StatusPill` breathing pulse and `CardPanel` probing shimmer cleanly resume after restoring from tray while still consuming 0% CPU when hidden.

## v1.3.0 — 2026-12-17

### Flagship Animations, Design & System Tray Experience
- **Custom Windows 11 Tray Flyout (`App/TrayFlyout.cs`)**: Left-clicking the system tray icon opens an animated slide-up/fade-in quick panel right above the taskbar with live active connection hero stats, mini latency sparkline, mode switcher, one-click connection cards, and quick action buttons.
- **60fps On-Demand Animation Engine (`App/Animator.cs`)**: Zero idle CPU (`Timer` runs only during active transitions) powering smooth cubic-eased sliding pills (`SegmentedBar`), sliding toggle knobs & color morphs (`ToggleSwitch`), gliding tab underlines (`FluentTabControl`), smooth hover transitions (`RoundedButton` & `MetricCard`), animated score bars, breathing live status dot (`StatusPill`), and a 2px live-probing top shimmer on the connections card.
- **Elevated Fluent Design**: Deeper obsidian-navy dark palette with subtle glass top-sheen gradients, Windows 11 rounded popup corners (`DWMWA_WINDOW_CORNER_PREFERENCE`), cardinal-spline glowing sparklines, active-row left accent stripe in the grid, glossy gradient tray icons, and a polished rounded right-click tray menu.

## v1.2.0 — 2026-12-17

### UI & Multi-Device Polish
- Redesigned **Settings** into 3 human-friendly tabs (*General & Presets*, *Monitoring & Failover*, *Test Destinations*) with one-click tuning profiles (*Balanced*, *Fast Failover*, *Ultra-Stable*, *Low Data*), Windows 11 toggle switches, visual target table editor, and portable **Export / Import** for multi-device use.
- Added full DPI scaling (100%–175%) and screen `WorkingArea` clamping across all dialogs and the main Dashboard, plus persistent window size/maximized state.
- Added responsive layout switching (2-row KPI strip and wrapping adapter toolbar on narrow/laptop screens `< 980px`).
- Replaced Win32 tab/dropdown controls with custom `FluentTabControl`, `SegmentedBar`, `BrandBadge`, `ToggleSwitch`, and contextual `AlertBanner` for crisp Dark and Light rendering with zero white Win32 borders.

### Practical Features
- Added on-demand **Test Speed** button and right-click menu action per adapter.
- Added **Switch To** quick-switch submenu in the notification-area tray menu and safe 63-character truncated status tooltips.
- Added configurable **Desktop Switch Notifications** (`NotifyOnSwitch`) showing target connection and failover reason.
- Added one-click **Apply Recommended Fixes** in Diagnostics (`DiagnosticsAnalyzer.SuggestTuning`) and healthy-streak visibility.
- Added keyboard shortcuts: `F5`, `Ctrl+D`, `Ctrl+H`, `Ctrl+,`, `Alt+Up`, `Alt+Down`.
- Added `Build-Release.ps1` one-command test, publish, portable staging, ZIP, SHA-256, and `--diagnose` smoke pipeline.

## v1.1.0 — 2026-12-16

### Bug Fixes & Reliability
- Fixed post-switch rapid flapping by adding an 8-second post-switch settle window, proper post-completion cycle spacing, staggered/serialized speed tests, and raising default `TimeoutMs` from `2200 ms` to `3500 ms`.
- Fixed truthful HTTPS-based probe loss & RTT reporting (TCP-connected / TLS-failed probes no longer report `0%` loss; HTTP `5xx` is treated as failure).
- Skipped non-routable link-local-only (`fe80::`) IPv6 probes to eliminate recurring `WSAEACCES` socket errors.
- Fixed `Probes.Speed` to measure payload transfer time after response headers arrive instead of including TCP/TLS handshake latency.
- Fixed `Dashboard.SwitchTo` rollback check to inspect both `Pending` and `PendingInterfaces`, guarded all `async void` handlers, hardened `WindowsNetwork.Read()` against hot-unplug `ERROR_NOT_FOUND` and duplicate route keys, and expanded virtual/VPN adapter exclusions.

### Diagnostics & Modern Dashboard
- Added `Core/Diagnostics.cs` (`DiagnosticsAnalyzer`) and `App/DiagnosticsDialog.cs`, enriched `--diagnose` JSON with `Findings` and `AutomaticMetric`.
- Added `SwitchPolicy.ChooseWithReason` and themed `HistoryDialog` with color-coded outcomes.
- Upgraded `Dashboard` with Windows 11 dark title bars (`DwmSetWindowAttribute`), KPI hero cards, live latency sparkline, vector adapter icons, custom-painted health pills & score bars, and flicker-free in-place grid updates.

## v1.0.0 — 2026-12-16

- Initial Stable release with proxy-aware `InterfaceMetric` + `RouteMetric` switching, FlClash/TUN compatibility, journaled rollback/recovery, and standalone `Restore-Network.ps1` / `Restore-Network.cmd`.
