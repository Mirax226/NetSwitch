# NETSWITCH-002 — NetSwitch 1.0.0-rc.2 acceptance

**Release verdict** — RC retained. Stable 1.0 requires live switching, egress verification and restoration in a separate Windows routing environment with independent recovery.

**Baseline** — `fc333e18e3ced9661084b8b852b52be67042ef68`. The original report is preserved in Git at that revision.

**Application source commit** — `dac2c08b827bda73be52dc2bbc58a460620c2191`. The executable reports this source revision in its product version. The repository delivery commit adds the current tests and documents.

**Host** — Windows 11 Pro x64, build 26300. .NET SDK 10.0.405. This process was standard-user. Ethernet, Wi-Fi, USB tethering, Windows System Proxy and FlClash were available. Hyper-V/Sandbox were disabled, and no separate Windows network lab, Windows 10 client, cellular broadband modem, standalone VPN, or Tailscale installation was available for this run.

## Five carried acceptance items

| Item | Cause | Change or remaining action | Retest and evidence |
| --- | --- | --- | --- |
| RAM target | The baseline working set was 188.1 MiB, with 86.8 MiB private committed memory. Windows accounts resident runtime/image/shared pages in the working set. | Tried a stronger .NET GC memory setting. Matched 120-second trials reached 176.8 MiB with the original configuration and 177.1 MiB with the stronger setting. Retained the original GC setting. | `FAIL` for the footprint target. See the final soak and the two short-run measurements. The RAM thresholds are optimization objectives. |
| LAN traffic during switching | Safe, independent Windows recovery was unavailable, so an elevated switch was not induced on the host. | Added protection against taking precedence away from the currently selected unmanaged default and rechecked the effective route before manual or automatic writes. | `BLOCKED` for live LAN traffic during a switch. The synthetic regression passed. See the soak's Windows route and route-journal comparison for monitoring-mode evidence. |
| IPv4 and IPv6 | The IPv6 binding exists, but the host has no global IPv6 source. Ordinary IPv6 TCP loopback was denied and UDP timed out before invoking the NetSwitch binding. | Ran public IPv4 HTTPS with five alternate destinations. The public-HTTPS target validator now rejects local and common non-routable addresses, while allowing a local DNS resolver. | `PASS` for direct IPv4 HTTPS with alternate targets. `BLOCKED` for operational IPv6 and dual-stack switching. See native summaries and Windows socket results. |
| Proxy compatibility | The default targets yielded TLS failure even after a TCP handshake. There were no independent live VPN or Tailscale setups. | Verified direct TLS with alternate destinations under the actual Windows System Proxy and FlClash configuration, and tested HTTP and SOCKS5 bypass with configured local fixtures. | `BLOCKED` for full compatibility across the requested five configurations. TCP/TLS on the physical paths and bypass of the test HTTP/SOCKS5 endpoints passed. |
| Start with Windows | A fresh sign-in was unavailable in a disposable Windows environment. The host had no NetSwitch Run entry. | Checked the existing startup toggle and staging. The packaged duplicate was invoked with `--tray`, and the running release built the visible notification icon. | `BLOCKED` for Windows sign-in launching NetSwitch automatically. The Windows harness verified tray content and Exit plus startup-settings staging. |

## Real network evidence

The final executable's diagnostic constrained Windows route lookup and the socket interface and local source on each physical interface. The ordinary route index for all five alternate IPv4 destinations was FlClash `38`. The corresponding constrained indices were Ethernet `13`, Wi-Fi `11` and USB tethering `10`.

| Physical interface | TCP connections | Authenticated IPv4 HTTPS |
| --- | ---: | ---: |
| Ethernet | 5/5 | 5/5 |
| Wi-Fi | 5/5 | 4/5 |
| USB tethering | 5/5 | 4/5 |

The default IPv4 targets established six bound TCP connections but delivered zero valid HTTPS responses. The observed failures were corrupt TLS framing or a peer reset. The alternate public hosts returned ten HTTP 200 responses and three HTTP 404 responses over valid TLS. HTTP 404 confirms an authenticated server response. The initial alternate trial had five hits on Ethernet and timeouts on the other interfaces. The final round shows all three physical interfaces reaching the Internet, with transient destination failures still possible.

The independent-path result covers sockets using the selected interface and source in Windows, with authenticated responses on all three interfaces while Windows' ordinary path used FlClash. No physical packet capture or live post-switch egress was available. A tunnel or filter below Winsock can still intercept traffic. The app reported the unmanaged path, which makes its automatic write path skip the switch when armed.

IPv4 UDP loopback passed. No interface reported a valid direct DNS response with its detected resolvers or the five additional public resolvers. In the auxiliary UDP control, all nine queries were sent, three resolvers on each of three interfaces, and no reply reached the socket before the three-second deadline. This localizes the observed failure to UDP response delivery on the tested paths. The HTTPS monitor used explicit IPv4 addresses and normal hostname certificate validation, so direct DNS failure did not select an interface. A core regression confirmed that one unavailable target does not set the entire link offline. An auxiliary run of the same speed-probe code measured about 2.31 Mbps on Ethernet and 2.34 Mbps on USB tethering. The Wi-Fi sample was unavailable. No controlled degradation or real failover was exercised.

The Windows System Proxy was enabled. FlClash's ordinary routing precedence was observed directly. Local TLS fixtures presented a valid certificate for a DNS hostname that would ordinarily use the configured HTTP or SOCKS5 proxy. The direct handler reached the TLS server, and neither proxy listener received a connection. The application makes no proxy configuration writes. Standalone VPN and Tailscale end-to-end behavior remain unverified. The routing simulation covers the unmanaged-default guard, strict refusal before writes, rollback, and restoration.

## Final checklist

The checklist has 27 items. Requirements for live operation are `BLOCKED` when the available evidence comes from simulations. The explicit simulation requirement is marked on its own row.

| Acceptance item | Result | Evidence |
| --- | --- | --- |
| Discover network adapters | PASS | Native inventory of four physical adapters |
| Simultaneous Ethernet and Wi-Fi | PASS | Both and USB tethering were probed during live Windows cycles |
| Independent probing and binding | PASS | 13 authenticated WAN responses using constrained sockets while the normal route used interface 38 |
| Smart Auto selects the better connection | BLOCKED | Policy tests passed. No live route switch. |
| Priority order selects the primary | BLOCKED | Policy tests passed. No live route switch. |
| Primary outage transfers to backup | BLOCKED | Simulated switches passed. No live induced outage. |
| Poor speed or quality causes failover | BLOCKED | Policy and speed probes tested. No controlled live degradation. |
| Automatic return after recovery | BLOCKED | Simulation passed. No live recovery. |
| Prevent repeated switching | BLOCKED | Cooldown and margin tested in policy. No live oscillation run. |
| All uplinks lose Internet | BLOCKED | Offline policy simulation passed. |
| Recover from total outage | BLOCKED | Confirmation tested in simulation. |
| Add and remove a network adapter during use | BLOCKED | Hotplug simulated and native inventory refreshed. No live disconnect/reconnect. |
| Manual network selection | BLOCKED | Shared transaction path verified in simulation. No live selection. |
| Preserve LAN during switching | BLOCKED | Lab and independent recovery unavailable. |
| IPv4 and IPv6 | BLOCKED | Real IPv4 HTTPS works with alternate targets. No operational host IPv6. |
| System proxy, local proxies, TUN, VPN and Tailscale | BLOCKED | HTTP and SOCKS5 fixtures passed. System Proxy and FlClash observed in use. Separate VPN/Tailscale live runs outstanding. |
| Preserve dedicated VPN routes in a switch | BLOCKED | Unmanaged-route guard and restoration passed in simulation. |
| Roll back a failed live switch | BLOCKED | Verification failure and partial writes passed in simulation. |
| Restore original metrics after a live switch | BLOCKED | Simulation passed. Read-only soak checks host route state. |
| System Tray | PASS | Windows tray created and menu and Exit checked. |
| Start with Windows | BLOCKED | Settings staging and the packaged tray path checked. No fresh Windows login. |
| Save and restore settings | PASS | UTF-8 round trip and Windows dialog integration. |
| Prevent simultaneous instances | PASS | Second invocation of the same release returned `2` during the soak. |
| Recover after a live crash | BLOCKED | The persisted recovery journal was exercised in simulation. No live forced crash after route mutation. |
| Measure CPU, startup and meet preferred RAM target | FAIL | Retest values below. Working set exceeds the target. |
| Run final release for at least 30 minutes | PASS | See exact executable soak result below. |
| At least 50 simulated switch and restore cycles | PASS | 50 full dual-stack route-table cycles and 50 priority policy cycles. |

**Checklist** — 8 PASS, 1 FAIL, 18 BLOCKED. Automated results were 33 PASS in the core suite and 8 PASS, 0 FAIL, 2 BLOCKED in the Windows suite.

## Release executable and endurance

- Desktop executable `C:\Users\Mirax\Desktop\NetSwitch\NetSwitch.exe`. Previous RC backed up as `NetSwitch-1.0.0-RC1.exe` before replacement.
- Windows x64, self-contained single-file build. Product version `1.0.0-rc.2+dac2c08b827bda73be52dc2bbc58a460620c2191`. Size 51734846 bytes (49.3 MiB). SHA-256 `78aca5aa8beff05351eec182a6adcf816d7d85d986d91d5888bfa4998d1b21d5`.
- Portable ZIP `artifacts/NetSwitch-1.0.0-rc.2-win-x64.zip`. The ZIP includes the verified executable, docs and the test evidence in its `evidence/` folder.

| Metric | RC2 observed |
| --- | ---: |
| Monitored seconds | 1800.02 |
| Completed health cycles | 351 |
| Average CPU across 12 logical processors | 0.067% |
| Peak sampled CPU | 2.21% |
| Working set at end | 183.7 MiB |
| Peak sampled working set | 196.7 MiB |
| Private committed memory at end | 85.4 MiB |
| Managed startup to dashboard and tray readiness | 0.955 s |
| Monitor exceptions | 0 |
| Tray icon / menu entries | Created / 9 |
| Exit codes, soak / second instance | 0 / 2 |

Private committed memory at minute 11.4 was 86.0 MiB. The sampled values remained in a narrow range after warmup. The process test measures 30 minutes of behavior under the observed workload. The full Windows active route table, including default and specific routes, was identical before and after the monitor run. The application's routing recovery journal was unchanged. The exact evidence is in `release-soak.json`, `release-run-summary.json` and `soak-checkpoints.json`.

The soak used the unarmed monitor with default targets. It did not exercise network switching. For the remaining cases, use the [isolated Windows acceptance checklist](MANUAL_ACCEPTANCE_FA.md).
