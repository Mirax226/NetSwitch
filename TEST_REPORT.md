# NetSwitch 1.0.0 test report

**Date** — 2026-12-16

**Release verdict** — Release candidate. Stable 1.0 on HOLD pending live routing and end-to-end Internet acceptance.

**Host** — Windows 11 Pro x64, build 26300. Windows 10 and a cellular broadband modem were unavailable for testing.

**Application source commit** — e10c54e9d9b3596a01928841858be9ff716c503f

## Build and artifact

- .NET 10 LTS, SDK 10.0.405, Windows Forms and Windows native networking. Build and self-contained single-file publish succeeded with zero compilation warnings and errors.
- Executable `C:\Users\Mirax\Desktop\NetSwitch\NetSwitch.exe` (portable, unsigned, x64, file version 1.0.0.0).
- Size **51,733,749 bytes** (49.3 MiB). SHA-256 `70675d7cea7ae9e693d31af11c0f1857d70b4b3107ee9911a551fff7b141a248`.
- Source `G:\Agent\GitHub\NetSwitch`. The shipped executable was launched directly and the endurance test used these exact bytes.

## Results

- Automated core and Windows checks — **38 PASS, 0 FAIL, 2 BLOCKED**. Core 32 PASS. Windows 6 PASS, 2 BLOCKED. The Windows checks include real IPv4 TCP and UDP sockets, authenticated HTTPS with a local certificate fixture, a fail-closed source check, dashboard and tray initialization, and settings staging.
- Acceptance checklist — **22 PASS, 1 FAIL, 4 BLOCKED**. Simulations are annotated. The performance failure is the preferred working-set target.
- The release executable's native diagnostic found four physical adapters and three usable interfaces with defaults. Ethernet, Wi-Fi, and USB tethering were present concurrently.
- Six IPv4 TCP connections completed with the requested interface and corresponding local source confirmed by Winsock. Windows' ordinary IPv4 route selected FlClash for those targets. The native diagnostic observed invalid TLS replies or connection resets from the public targets. The separate local TLS fixture authenticated successfully. Direct WAN HTTPS, DNS and download estimation could therefore not be accepted end to end on this host.
- IPv6 default-route lookup worked. The unbound Windows loopback control failed independently for IPv6 TCP (access denied) and UDP (no datagram before timeout). No system networking or security settings were changed.
- Unsafe host route mutations were excluded. Windows Sandbox and Hyper-V were disabled and a separate Windows routing test environment was unavailable. The 50 switching cycles used a controlled simulated routing table. The host's IPv4 and IPv6 default route indices, next hops, and metrics matched before and after the soak.

## Acceptance checklist

| Acceptance item | Result | Evidence |
| --- | --- | --- |
| Discover network adapters | PASS | Native Windows discovery and profile names |
| Simultaneous Ethernet and Wi-Fi | PASS | Native discovery and concurrent probe runs, with USB tethering also present |
| Independent probing and binding | PASS | Six live IPv4 TCP handshakes with interface and source checks, plus IPv4 UDP control |
| Pick best connection in Smart Auto | PASS | Policy simulation |
| Change priority order | PASS | Reordered candidate selection in policy simulation |
| Switch on primary outage | PASS | Policy and route-table simulation |
| Switch on poor connection | PASS | Quality calculations and policy simulation |
| Return after stable recovery | PASS | Policy and route-table simulation |
| Prevent flapping | PASS | Margin, consecutive cycles and cooldown tests |
| All connections offline | PASS | Policy simulation produced no change |
| Recover from total outage | PASS | Policy simulation required consecutive healthy cycles |
| Add and remove an adapter during execution | PASS | Removal and reappearance simulated, with inventory rebuilt each live probe cycle |
| Manual network selection | PASS | Manual policy and shared transaction path simulated |
| Preserve existing LAN traffic during switching | BLOCKED | Routing code edits default routes only. Live LAN traffic during an elevated switch was not exercised. |
| IPv4 and IPv6 | BLOCKED | Live IPv4 binding and simulated dual-stack route changes passed. Unbound IPv6 controls failed on the host. |
| Proxy compatibility | BLOCKED | FlClash precedence and HTTPS proxy bypass were observed in the native diagnostic and controlled handler test. Live authenticated public HTTPS and SOCKS integration remain unverified. |
| VPN routes remain outside managed changes | PASS | Simulated unmanaged-route precedence rejected writes. Host route inventory was read-only. |
| Roll back failed switching | PASS | Failed verification, partial write and prior-switch recovery simulated |
| Restore original routing metrics | PASS | Original metrics restored in simulated transactions |
| Notification area | PASS | Live tray icon creation, nine menu entries including its separator, and Exit action in the Windows harness |
| Start with Windows | BLOCKED | Settings toggle staged successfully. A fresh Windows sign-in was not exercised. |
| Save and restore settings | PASS | UTF-8 round trip and Windows settings dialog |
| Prevent simultaneous instances | PASS | Second invocation of the packaged executable returned exit code 2 |
| Recover after a crash | PASS | Pending journal and partial transaction simulated using persisted JSON |
| Measure CPU and RAM | FAIL | CPU and startup measurements met targets. Working set exceeded the preferred 100 MiB. |
| Run for at least 30 minutes | PASS | Exact release executable. See endurance measurements below. |
| Perform 50 switching and restoration cycles | PASS | 50 dual-stack transitions and restorations, plus 50 selection-policy failover/recovery cycles, simulated |

## Endurance measurements

| Metric | Observed |
| --- | ---: |
| Monitored time | 1800.09 seconds |
| Completed health cycles | 351 |
| CPU average across 12 logical processors | 0.071% |
| CPU peak sampled interval | 2.55% |
| Working set at end | 188.1 MiB |
| Peak observed working set | 197.1 MiB |
| Private committed memory at end | 86.8 MiB |
| Process launch to dashboard/tray readiness | about 1.1 seconds |
| Longest measured gap between UI timer ticks | 478.9 ms (250 ms nominal) |
| Background-monitor exceptions | 0 |

The run used the default five-second interval, three connected physical interfaces, and the normal Windows dashboard and tray. No elevated route changes were enabled. The working-set preference remains unmet. The CPU percentage is normalized across logical processors, and the timing results apply to the Windows 11 test machine.

`Probe loss` measures TCP connection-probe failure. Raw ICMP packet loss was outside the implemented measurement. NetSwitch can preserve monitoring during proxy use and report an unmanaged path. Full-tunnel routing can prevent physical-interface switching from changing the system's effective Internet path.
