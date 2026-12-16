# NetSwitch User Guide (v1.2)

## Monitor and Select a Connection

The dashboard displays every physical network adapter with live health badges, quality scores, latency, probe loss, jitter, speed, priority, and routing state, along with a live latency trend sparkline. Double-click any row or click **Diagnostics** (`Ctrl+D`) to inspect per-endpoint HTTPS/TCP/DNS probe results, Windows routing metrics, and automated health recommendations.

| Mode | Behavior |
|---|---|
| **Smart Auto** | Switches to a confirmed healthy alternative once it beats the active connection by the configured score margin and cooldown has elapsed. A confirmed outage bypasses cooldown for fast failover. |
| **Priority** | Prefers the highest-ranked usable connection (**↑ Move Up** / **↓ Move Down** or `Alt+Up` / `Alt+Down`). Continues checking standby links and returns to a higher-priority link after consecutive healthy recovery cycles. |
| **Manual** | Select a connection and click **Use Manually** (or use **Switch To** in the notification-area tray menu). NetSwitch verifies a healthy direct HTTPS path before switching and alerts you if the chosen link becomes unusable. |

### Connection Actions & Shortcuts

- **Check Now (`F5`)**: Runs an immediate probe cycle across all physical adapters.
- **Pause / Resume**: Pauses background probing while preserving current Windows routing.
- **Test Speed**: Runs an on-demand lightweight download speed check on the selected adapter.
- **Rename / Exclude / Disable Speed**: Customize display aliases, exclude adapters from automatic management (restore defaults first when switching is armed), or disable periodic speed tests on metered links.
- **Diagnostics (`Ctrl+D`) / History (`Ctrl+H`) / Settings (`Ctrl+,`)**: Open the Health Inspector, Switch History (with failover reasons), or Settings dialog.

## Direct Health & Speed Probes

NetSwitch constrains Windows route lookup to each physical interface (`GetBestRoute2`), pins Winsock's `IP_UNICAST_IF` option, binds to the adapter's matching local source IP, and bypasses system proxies (`UseProxy = false`).

- **Authenticated HTTPS**: Probes validate TLS certificates normally and treat HTTP `< 500` as reachable. **Probe loss** reflects the rolling proportion of failed HTTPS probes (not just TCP connects).
- **IPv4 / IPv6 Handling**: IPv6 probes are automatically skipped on adapters that only have link-local (`fe80::`) addresses without a global unicast IPv6 address, preventing false errors on IPv4-only routers.
- **DNS**: Direct UDP port 53 checks are reported separately for diagnostics; blocked UDP DNS does not mark a link offline when authenticated HTTPS succeeds.
- **Speed Test**: Runs staggered one adapter at a time to avoid saturating shared routers, measuring transfer throughput after response headers arrive so TCP/TLS handshake latency does not distort Mbps readings.

## Settings, Presets & Multi-Device Portability

Open **Settings** (`Ctrl+,`) to configure NetSwitch across three tabs:

1. **General & Presets**: Pick a one-click profile (**Balanced**, **Fast Failover**, **Ultra-Stable / Anti-Flap**, or **Low Data**), choose appearance (**Follow System**, **Dark**, **Light**), and toggle **Start with Windows**, **Desktop Switch Notifications**, and **FlClash / Proxy TUN Compatibility**.
2. **Monitoring & Failover**: Fine-tune check interval, probe timeout, offline/poor/recovery cycles, cooldown, latency/loss/speed thresholds, and speed test size.
3. **Test Destinations**: Add, edit, or remove 2–6 HTTPS endpoints (across at least 2 distinct hosts) with matching public IPv4/IPv6 literals, plus the speed test endpoint.

Use **Export…** and **Import…** in Settings to copy your tuned configuration and test destinations to another Windows device; device-specific adapter GUIDs and priorities are automatically stripped on export and preserved on import.

## Diagnostics & Automated Recommendations

The **Diagnostics & Health Inspector** (`Ctrl+D`) analyzes your live snapshot and recent switch history to flag issues such as rapid flapping, tight TLS timeouts, shared IPv4 gateways across multiple adapters, unmanaged VPN overlays, or pending recovery journals. When actionable tuning fixes are detected, click **Apply Recommended Fixes** to update settings in one click.

## Windows Routing, Proxy Overlays & Emergency Recovery

- **Enable Switching** requests normal Windows UAC elevation and updates both `InterfaceMetric` and `RouteMetric` transactionally while journaling original automatic/manual metric states in `%LOCALAPPDATA%\NetSwitch\routing-recovery.json`.
- With **FlClash / Proxy TUN Compatibility** enabled (default), NetSwitch detects split-route TUN overlays (FlClash, Mihomo, etc.) without modifying proxy configs or restarting the proxy, manages physical `InterfaceMetric` priority so proxy cores route over the selected uplink, and still refuses to override competing unmanaged `0.0.0.0/0` default routes.
- **Restore Defaults** reverts all saved route and interface metrics and disables switching.
- **Offline Emergency Recovery**: If NetSwitch is closed unexpectedly, exit NetSwitch from the tray menu if running, then run `Restore-Network.cmd` (kept alongside `Restore-Network.ps1`) and approve UAC.
