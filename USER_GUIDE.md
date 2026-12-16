# NetSwitch user guide

## Monitor and select a connection

The dashboard shows Windows' preferred paths to the configured probe targets. Open **Network Details** to see a network's Windows name, adapter alias and ID, addresses, gateways, interface metrics, default-route metrics, and direct DNS and HTTPS results. An unmanaged path can coexist with a preferred physical interface. For example, a VPN may carry IPv4 while Wi-Fi carries IPv6.

| Mode | Behavior |
|---|---|
| Smart Auto | Chooses a confirmed healthy alternative after the score margin and cooldown. A confirmed outage can bypass the cooldown. |
| Priority | Keeps the highest-ranked usable network. **Move Up** and **Move Down** set the order. The app keeps checking standby connections and returns to a higher-priority connection after stable recovery. |
| Manual | Select a network and choose **Use Manually**. NetSwitch checks that it has a healthy direct path before changing routes. Manual mode alerts you when Windows cannot use the chosen network and makes no automatic changes. |

Choose **Rename** for a display alias and **Exclude / Include** to change whether NetSwitch manages an interface. Restore routing before changing which interfaces are managed in an armed session. Choose **Toggle Speed Test** to spare a metered connection. **Pause Monitoring** stops scheduled checks and keeps the current Windows route preference. Use **Restore Windows Defaults** to release that preference.

## Direct health tests

NetSwitch constrains Windows route lookup to the chosen interface, sets Winsock's unicast interface on each probe socket, and binds it to the matching local source address. HTTPS uses normal Windows certificate validation. DNS uses a small query to the configured resolvers and applicable adapter DNS servers. The default HTTPS checks target Cloudflare and Google.

**Probe loss** is the rolling proportion of TCP connection attempts without a reply. Latency is connection setup time and jitter is the change between consecutive cycle averages. If HTTPS works over one address family, the quality score uses that working family and reports the other family's HTTPS status separately. A usable network can still be marked poor if multiple destinations are slow or fail intermittently.

The speed estimate includes connection setup and reads at most the configured response-body allowance every 60 seconds by default. TCP, TLS and buffering add overhead. A stale or unsuccessful speed result appears as unavailable. Disable speed tests globally or individually when you want to limit traffic.

Under **Settings**, adjust monitoring, confirmation, score and speed thresholds. The **Test Destinations** tab accepts two to six HTTPS destinations on distinct hosts. Supply the IP addresses that serve those hostnames so NetSwitch can test HTTPS without relying on DNS through Windows' preferred interface. Leave an address blank to skip that family. Change destinations if access in your region makes the defaults unsuitable.

## Windows routing and recovery

NetSwitch starts with standard Windows permissions. **Enable Switching** uses normal UAC elevation. **Start with Windows** opens the monitoring app in the notification area for your Windows account. Enable switching after sign-in when you want the app to change routes.

NetSwitch changes metrics on managed default routes and leaves interface metrics and specific routes in place. It verifies the new Windows route and a direct HTTPS connection on each selected address family, then rolls back a failed switch. A family without healthy evidence keeps its current routing. During a public IP change, existing TCP connections may disconnect.

System proxy settings are outside NetSwitch's routing changes. Probes bypass HTTP and SOCKS proxy configuration. A VPN or TUN app can still take precedence over a physical route or intercept traffic below the socket. NetSwitch displays the unmanaged path and suspends automatic switching when one controls a probe destination.

The route recovery journal is under `%LOCALAPPDATA%\NetSwitch`. After a crash, reopen NetSwitch and use **Restore Windows Defaults**. If the journal reports a missing route, reconnect that adapter and retry. If Windows or another utility changed a saved route, NetSwitch keeps the journal for recovery and leaves the external setting alone. Restore first, then choose **Exit**, turn off **Start with Windows** if enabled, and remove the portable executable.
