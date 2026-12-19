using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NetSwitch.Core;

namespace NetSwitch.WindowsTests;

internal static class Program
{
    private static readonly Assembly App = Assembly.Load("NetSwitch");
    private const BindingFlags Internal = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic;

    [STAThread]
    private static int Main()
    {
        ApplicationConfiguration.Initialize();
        var cases = new (string Name, Action Run)[]
        {
            ("Windows v4 TCP socket interface constraint", () => Loopback(IPAddress.Loopback, SocketType.Stream)),
            ("Windows v6 TCP socket interface constraint", () => Loopback(IPAddress.IPv6Loopback, SocketType.Stream)),
            ("Windows v4 DNS datagram interface constraint", () => Loopback(IPAddress.Loopback, SocketType.Dgram)),
            ("Windows v6 DNS datagram interface constraint", () => Loopback(IPAddress.IPv6Loopback, SocketType.Dgram)),
            ("Windows rejects a source address outside the selected adapter", WrongSource),
            ("Windows bound HTTPS validates TLS with an HTTP proxy configured", () => Https("http")),
            ("Windows bound HTTPS validates TLS with a SOCKS5 proxy configured", () => Https("socks5")),
            ("Local and non-routable HTTPS targets cannot be classified as Internet", InternetTargets),
            ("Windows dashboard, tray menu and dark/light themes initialize", Dashboard),
            ("Windows settings dialog validates and stages changes", SettingsDialog),
            ("Windows diagnostics and history dialogs initialize in dark and light themes", Dialogs),
            ("Portable settings export strips device mappings and import preserves local adapters", PortableConfig),
            ("Windows 11 TrayFlyout initializes and renders in dark and light themes", TrayFlyoutTest),
            ("Floating MiniWidget initializes and renders live traffic in dark and light themes", MiniWidgetTest),
            ("FluentStepper, InsightsDialog (5 tabs), and SwitchToast render in dark and light themes", V2UiComponentsTest),
            ("Multi-WAN Download Manager completes HTTP Range download byte-accurately and renders UI", DownloadManagerTest),
            ("Popups never steal focus, support position/size customization, and sound volume scales PCM", V22SoundPopupAndFocusTest),
            ("Full Persian UI localizes Dashboard, Settings, Flyout, Insights, Diagnostics, History, and Downloader", V22PersianUiTest),
            ("In-app updater stages ZIP packages safely and Schedule/ConnectionNames dialogs render in English and Persian", V23UpdaterScheduleAndNamingTest)
        };
        var errors = 0;
        var blocked = 0;
        foreach (var (name, run) in cases)
        {
            try { run(); Console.WriteLine($"PASS {name}"); }
            catch (TestBlocked error) { blocked++; Console.WriteLine($"BLOCKED {name}: {error.Message}"); }
            catch (Exception error) { errors++; Console.WriteLine($"FAIL {name}: {error.GetBaseException().Message}"); }
        }
        Console.WriteLine($"Windows checks: {cases.Length - errors - blocked} PASS / {errors} FAIL / {blocked} BLOCKED");
        return errors == 0 ? 0 : 1;
    }

    private static void Loopback(IPAddress address, SocketType type)
    {
        using var server = new Socket(address.AddressFamily, type,
            type == SocketType.Stream ? ProtocolType.Tcp : ProtocolType.Udp);
        server.Bind(new IPEndPoint(address, 0));
        if (type == SocketType.Stream) server.Listen();
        var port = ((IPEndPoint)server.LocalEndPoint!).Port;
        using (var ordinary = new Socket(address.AddressFamily, type,
            type == SocketType.Stream ? ProtocolType.Tcp : ProtocolType.Udp))
        using (var control = new CancellationTokenSource(2000))
        {
            try
            {
                ordinary.ConnectAsync(new IPEndPoint(address, port), control.Token).AsTask().GetAwaiter().GetResult();
                Exchange(server, ordinary, address, type, control.Token);
            }
            catch (Exception error) when (error is SocketException or OperationCanceledException)
            {
                throw new TestBlocked($"Unbound Windows control failed first: {error.Message}");
            }
        }
        using var token = new CancellationTokenSource(3000);
        using var client = Connect(address, port, type, [address], token.Token).GetAwaiter().GetResult();
        Exchange(server, client, address, type, token.Token);
    }

    private static void Exchange(Socket server, Socket client, IPAddress address, SocketType type, CancellationToken token)
    {
        var expected = new byte[] { 78, 83, 1, 0 };
        using var accepted = type == SocketType.Stream ? server.AcceptAsync(token).AsTask().GetAwaiter().GetResult() : null;
        Require(client.Send(expected) == expected.Length, "Client performed an incomplete write.");
        var actual = new byte[4];
        if (accepted is not null)
        {
            using var stream = new NetworkStream(accepted);
            stream.ReadExactlyAsync(actual.AsMemory(), token).AsTask().GetAwaiter().GetResult();
        }
        else
        {
            var received = server.ReceiveFromAsync(actual.AsMemory(), SocketFlags.None, new IPEndPoint(address, 0), token)
                .AsTask().GetAwaiter().GetResult();
            Require(received.ReceivedBytes == actual.Length, "Incorrect UDP datagram size.");
        }
        Require(expected.SequenceEqual(actual), "The loopback peer received unexpected bytes.");
    }

    private static void WrongSource()
    {
        try { Connect(IPAddress.Loopback, 443, SocketType.Stream, [], CancellationToken.None).GetAwaiter().GetResult().Dispose(); }
        catch (InvalidOperationException error) when (error.Message.Contains("source address", StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException("The interface/source check did not refuse the connection.");
    }

    private static void InternetTargets()
    {
        var validate = Type("Preferences").GetMethod("Validate", Internal)!;
        var settings = new Settings();
        var original = settings.Targets[0];
        foreach (var address in new[] { "127.0.0.1", "10.1.2.3", "100.64.0.1", "172.31.0.3", "192.168.1.1", "169.254.1.2", "0.0.0.0", "224.0.0.1" })
            ExpectInvalid(original with { IPv4 = address });
        foreach (var address in new[] { "::1", "::", "fc00::1", "fe80::1", "ff02::1", "::ffff:127.0.0.1" })
            ExpectInvalid(original with { IPv6 = address });
        settings.Targets[0] = original with { DnsIPv4 = "192.168.1.1" };
        Require(Equals(validate.Invoke(null, [settings]), settings), "Public targets with a local DNS resolver should be accepted.");

        void ExpectInvalid(ProbeTarget target)
        {
            settings.Targets[0] = target;
            try { validate.Invoke(null, [settings]); }
            catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { return; }
            throw new InvalidOperationException("An HTTPS target used a non-public address: " + target);
        }
    }

    private static Task<Socket> Connect(IPAddress address, int port, SocketType type, IPAddress[] sources, CancellationToken token)
    {
        return (Task<Socket>)Type("WindowsNetwork").GetMethod("Connect", Internal)!
            .Invoke(null, [Adapter(address, sources), address, port, type, token, true])!;
    }

    private static object Adapter(IPAddress address, IPAddress[] sources)
    {
        var family = address.AddressFamily;
        var loop = NetworkInterface.GetAllNetworkInterfaces().First(adapter => adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback &&
            adapter.GetIPProperties().UnicastAddresses.Any(entry => entry.Address.Equals(address)));
        var properties = loop.GetIPProperties();
        var index = family == AddressFamily.InterNetwork ? properties.GetIPv4Properties().Index : properties.GetIPv6Properties().Index;
        return Activator.CreateInstance(Type("Adapter"), loop.Id, loop.Name, null, "Loopback fixture", (uint)index, true, false,
            sources, Array.Empty<IPAddress>(), Array.Empty<DefaultRoute>())!;
    }

    private static void Https(string proxyScheme) => HttpsAsync(proxyScheme).GetAwaiter().GetResult();

    private static async Task HttpsAsync(string proxyScheme)
    {
        const string probeHost = "netswitch-probe.invalid";
        using var rootKey = RSA.Create(2048);
        using var serverKey = RSA.Create(2048);
        var rootRequest = new CertificateRequest("CN=NetSwitch fixture CA", rootKey, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        var now = DateTimeOffset.UtcNow;
        using var root = rootRequest.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        var serverRequest = new CertificateRequest($"CN={probeHost}", serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(probeHost);
        serverRequest.CertificateExtensions.Add(san.Build());
        serverRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, critical: true));
        using var signed = serverRequest.Create(root, now.AddHours(-1), now.AddHours(1), [1, 2, 3]);
        using var certificateWithKey = signed.CopyWithPrivateKey(serverKey);
        var fixturePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var export = certificateWithKey.Export(X509ContentType.Pkcs12, fixturePassword);
        using var serverCertificate = X509CertificateLoader.LoadPkcs12(export, fixturePassword, X509KeyStorageFlags.UserKeySet);
        CryptographicOperations.ZeroMemory(export);
        var address = IPAddress.Loopback;
        using var server = new TcpListener(address, 0);
        server.Start();
        using var proxy = new TcpListener(address, 0);
        proxy.Start();
        var proxyPort = ((IPEndPoint)proxy.LocalEndpoint).Port;
        var port = ((IPEndPoint)server.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(6000);
        var serverTask = ServeTls(server, serverCertificate, timeout.Token);

        var uri = new Uri($"https://{probeHost}:{port}/probe");
        var endpointType = Type("Probes").GetNestedType("Endpoint", BindingFlags.NonPublic)!;
        var endpoint = Activator.CreateInstance(endpointType, uri, address, null)!;
        double? connected = null;
        Action<double> record = value => connected = value;
        using var handler = (SocketsHttpHandler)Type("Probes").GetMethod("Client", Internal)!
            .Invoke(null, [Adapter(address, [address]), endpoint, record, true])!;
        Require(!handler.UseProxy && !handler.AllowAutoRedirect, "The bound HTTPS handler may follow the system proxy or redirects.");
        var chain = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
        chain.CustomTrustStore.Add(root);
        handler.SslOptions.CertificateChainPolicy = chain;
        var originalProxy = HttpClient.DefaultProxy;
        using var client = new HttpClient(handler);
        string response;
        try
        {
            var configuredProxy = new WebProxy($"{proxyScheme}://127.0.0.1:{proxyPort}", BypassOnLocal: false);
            Require(!configuredProxy.IsBypassed(uri), "The fixture's URL must ordinarily be sent to its configured proxy.");
            HttpClient.DefaultProxy = configuredProxy;
            response = await client.GetStringAsync(uri, timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            if (serverTask.IsFaulted) await serverTask.ConfigureAwait(false);
            throw;
        }
        finally { HttpClient.DefaultProxy = originalProxy; }
        await serverTask.ConfigureAwait(false);
        Require(response == "OK" && connected.HasValue && !proxy.Pending(),
            "The bound and authenticated HTTPS response did not bypass the proxy.");
    }

    private static async Task ServeTls(TcpListener server, X509Certificate2 certificate, CancellationToken token)
    {
        using var connection = await server.AcceptTcpClientAsync(token).ConfigureAwait(false);
        await using var tls = new SslStream(connection.GetStream());
        await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token)
            .ConfigureAwait(false);
        using var reader = new StreamReader(tls, leaveOpen: true);
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { Length: > 0 }) { }
        await tls.WriteAsync("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: 2\r\n\r\nOK"u8.ToArray(), token)
            .ConfigureAwait(false);
        await tls.FlushAsync(token).ConfigureAwait(false);
    }

    private static void Dashboard()
    {
        var profile = Activator.CreateInstance(Type("Soak"), Path.Combine(Path.GetTempPath(), "NetSwitch-ui-unstarted.json"), 5);
        var type = Type("Dashboard");
        using var form = (Form)Activator.CreateInstance(type, Internal, null, [true, false, false, profile], null)!;
        _ = form.Handle;

        var tray = (NotifyIcon)type.GetField("tray", Internal)!.GetValue(form)!;
        var labels = tray.ContextMenuStrip!.Items.Cast<ToolStripItem>().Select(item => item.Text).ToArray();
        Require(tray.Icon is not null && tray.Visible && labels.Contains("Restore Original Settings") && labels.Contains("Exit"),
            "The Windows notification area has an incomplete menu.");
        var settings = (Settings)type.GetField("settings", Internal)!.GetValue(form)!;
        var theme = type.GetMethod("Theme", Internal)!;
        settings.Theme = "Dark";
        theme.Invoke(form, null);
        var dark = form.BackColor;
        settings.Theme = "Light";
        theme.Invoke(form, null);
        Require(dark.GetBrightness() < 0.3 && form.BackColor.GetBrightness() > 0.7,
            "The dashboard did not apply both appearance modes.");
        var table = Descendants(form).OfType<DataGridView>().Single();
        Require(table.Columns.Contains("Probe loss") && table.Columns.Contains("Route") && table.Columns.Contains("Traffic"),
            "Required dashboard columns are missing.");
        Require(labels.Contains("Switch to Next Best") && labels.Contains("Floating Mini Widget"),
            "Tray menu is missing Next Best or Floating Widget items.");
        Require(tray.ContextMenuStrip.Items.Count <= 14,
            $"Tray menu has too many top-level items for Surface HiDPI ({tray.ContextMenuStrip.Items.Count}).");

        var captureDir = Environment.GetEnvironmentVariable("NETSWITCH_CAPTURE_DIR");

        // Verify v2.4 adapter icon tiles render cleanly across all 4 kinds in dark & light themes
        var uiDraw = Type("UiDraw");
        var drawTile = uiDraw.GetMethod("DrawAdapterTile", Internal)!;
        var adapterTint = uiDraw.GetMethod("AdapterTint", Internal)!;
        var darkPalette = Type("ThemePalette").GetProperty("DarkTheme", Internal)!.GetValue(null)!;
        var lightPalette = Type("ThemePalette").GetProperty("LightTheme", Internal)!.GetValue(null)!;
        string[] kinds = ["Wi-Fi", "Ethernet", "Mobile broadband", "USB tethering"];
        using (var bmp = new Bitmap(320, 180, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.FromArgb(12, 17, 28));
            for (var i = 0; i < kinds.Length; i++)
            {
                var tintDark = (Color)adapterTint.Invoke(null, [kinds[i], darkPalette, true])!;
                drawTile.Invoke(null, [g, new Rectangle(16 + i * 74, 16, 62, 62), kinds[i], tintDark, darkPalette, true]);
            }
            using (var lightBg = new SolidBrush(Color.FromArgb(246, 248, 252)))
                g.FillRectangle(lightBg, 0, 96, 320, 84);
            for (var i = 0; i < kinds.Length; i++)
            {
                var tintLight = (Color)adapterTint.Invoke(null, [kinds[i], lightPalette, true])!;
                drawTile.Invoke(null, [g, new Rectangle(16 + i * 74, 108, 62, 62), kinds[i], tintLight, lightPalette, true]);
            }
            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                bmp.Save(Path.Combine(captureDir, "icon-kit-verify.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        if (!string.IsNullOrWhiteSpace(captureDir))
            CaptureDashboardScreenshots(form, type, settings, theme, captureDir);

        tray.ContextMenuStrip.Items[^1].PerformClick();
        Require(form.IsDisposed, "Exit did not close the dashboard.");
    }

    private static void CaptureDashboardScreenshots(Form form, Type dashType, Settings settings, MethodInfo theme, string captureDir)
    {
        Directory.CreateDirectory(captureDir);
        var adapterType = Type("Adapter");
        var readoutType = Type("Readout");
        var snapshotType = Type("MonitorSnapshot");

        object MakeAdapter(string id, string name, string netName, string kind, uint idx, bool up, string ip, string gw, uint ifMetric) =>
            Activator.CreateInstance(adapterType, id, name, netName, kind, idx, up, true,
                new[] { IPAddress.Parse(ip) }, new[] { IPAddress.Parse("1.1.1.1") },
                up ? new[] { new DefaultRoute(new(id, 2, gw), 1, ifMetric, false) } : Array.Empty<DefaultRoute>())!;

        var a1 = MakeAdapter("11111111-1111-1111-1111-111111111111", "Ethernet", "Office Fiber", "Ethernet", 13, true, "192.168.1.100", "192.168.1.1", 5);
        var a2 = MakeAdapter("22222222-2222-2222-2222-222222222222", "Wi-Fi", "Mirax 5G", "Wi-Fi", 11, true, "192.168.0.3", "192.168.0.1", 55);
        var a3 = MakeAdapter("33333333-3333-3333-3333-333333333333", "Ethernet 3", "USB Hotspot", "USB tethering", 10, true, "10.204.10.2", "10.204.10.1", 55);
        var a4 = MakeAdapter("44444444-4444-4444-4444-444444444444", "Ethernet 2", "Backup LTE", "Mobile broadband", 8, false, "10.0.0.2", "10.0.0.1", 75);

        var q1 = new Quality(new("11111111-1111-1111-1111-111111111111", 94, 12, 0, 0, 6), Health.Excellent, 28.4, 0, 2.1, 46.8, true, true, true, false);
        var q2 = new Quality(new("22222222-2222-2222-2222-222222222222", 79, 8, 0, 0, 6), Health.Good, 74.2, 0, 8.4, 18.5, true, true, true, false);
        var q3 = new Quality(new("33333333-3333-3333-3333-333333333333", 52, 0, 0, 2, 6), Health.Poor, 435.0, 33.3, 48.2, 1.2, false, true, true, false);
        var q4 = new Quality(new("44444444-4444-4444-4444-444444444444", null, 0, 3, 0, 0), Health.Offline, null, 100, null, null, false, false, false, false);

        double?[] hist1 = [34, 31, 29, 32, 27, 26, 30, 28, 25, 29, 27, 28, 31, 26, 28];
        var t1 = new TrafficSnapshot(2_450_000, 310_000, 148_000_000, 24_000_000);
        var t2 = new TrafficSnapshot(14_200, 3_100, 12_000_000, 2_000_000);
        var readouts = Array.CreateInstance(readoutType, 4);
        readouts.SetValue(Activator.CreateInstance(readoutType, a1, q1, Array.Empty<ProbeEndpointSnapshot>(), hist1, t1), 0);
        readouts.SetValue(Activator.CreateInstance(readoutType, a2, q2, Array.Empty<ProbeEndpointSnapshot>(), new double?[] { 70, 75, 74 }, t2), 1);
        readouts.SetValue(Activator.CreateInstance(readoutType, a3, q3, Array.Empty<ProbeEndpointSnapshot>(), new double?[] { 410, 440, 435 }, null), 2);
        readouts.SetValue(Activator.CreateInstance(readoutType, a4, q4, Array.Empty<ProbeEndpointSnapshot>(), Array.Empty<double?>(), null), 3);

        var preferred = new Dictionary<int, uint[]> { [2] = [38] };
        var snap = Activator.CreateInstance(snapshotType, readouts, "11111111-1111-1111-1111-111111111111",
            "Proxy/TUN overlay active; managing physical egress priority.", preferred, true, true);
        dashType.GetField("snapshot", Internal)!.SetValue(form, snap);
        dashType.GetField("armed", Internal)!.SetValue(form, true);
        var render = dashType.GetMethod("Render", Internal)!;

        var clock = (System.Windows.Forms.Timer)dashType.GetField("clock", Internal)!.GetValue(form)!;
        clock.Stop();
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-32000, -32000);
        form.ShowInTaskbar = false;
        form.Show();

        // 1 & 2: Normal 1220x700 Dark & Light (Switching Active + Proxy/TUN)
        form.ClientSize = new Size(1220, 700);
        foreach (var mode in new[] { "Dark", "Light" })
        {
            settings.Theme = mode;
            theme.Invoke(form, null);
            render.Invoke(form, null);
            SaveFormShot(form, Path.Combine(captureDir, $"dashboard-{mode.ToLowerInvariant()}-normal.png"));
        }

        // 3: Compact laptop size (860x580) Dark — verifies responsive 2-row KPI & wrapped toolbar
        settings.Theme = "Dark";
        theme.Invoke(form, null);
        form.ClientSize = new Size(860, 580);
        render.Invoke(form, null);
        SaveFormShot(form, Path.Combine(captureDir, "dashboard-dark-compact.png"));

        // 4: Alert Banner state (Monitoring Only + Unmanaged Overlay)
        form.ClientSize = new Size(1160, 660);
        dashType.GetField("armed", Internal)!.SetValue(form, false);
        var alertSnap = Activator.CreateInstance(snapshotType, readouts, "11111111-1111-1111-1111-111111111111",
            "VPN, tunnel, or unmanaged path has precedence for some test destinations.", preferred, true, false);
        dashType.GetField("snapshot", Internal)!.SetValue(form, alertSnap);
        render.Invoke(form, null);
        SaveFormShot(form, Path.Combine(captureDir, "dashboard-dark-alert.png"));

        form.Hide();
    }

    private static void SaveFormShot(Form form, string path)
    {
        form.PerformLayout();
        Application.DoEvents();
        using var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
        bmp.Save(path);
    }

    private static void Dialogs()
    {
        var switchEventType = Type("SwitchEvent");
        var listType = typeof(List<>).MakeGenericType(switchEventType);
        var events = Activator.CreateInstance(listType)!;
        listType.GetMethod("Add")!.Invoke(events, [Activator.CreateInstance(switchEventType, DateTimeOffset.UtcNow, "Ethernet", "Switched — Offline failover")]);

        var captureDir = Environment.GetEnvironmentVariable("NETSWITCH_CAPTURE_DIR");

        foreach (var dark in new[] { true, false })
        {
            using var history = (Form)Activator.CreateInstance(Type("HistoryDialog"), Internal, null, [events, null, dark], null)!;
            _ = history.Handle;
            Require(Descendants(history).OfType<DataGridView>().Single().RowCount == 1, "HistoryDialog did not populate rows.");

            var adapterType = Type("Adapter");
            var displayDelegateType = typeof(Func<,>).MakeGenericType(adapterType, typeof(string));
            var displayMethod = typeof(Program).GetMethod(nameof(StubDisplayName), Internal)!.MakeGenericMethod(adapterType);
            var displayDelegate = Delegate.CreateDelegate(displayDelegateType, displayMethod);
            var snapshotType = Type("MonitorSnapshot");
            var refreshDelegateType = typeof(Func<>).MakeGenericType(typeof(Task<>).MakeGenericType(snapshotType));
            var refreshMethod = typeof(Program).GetMethod(nameof(StubRefresh), Internal)!.MakeGenericMethod(snapshotType);
            var refreshDelegate = Delegate.CreateDelegate(refreshDelegateType, refreshMethod);
            Func<IReadOnlyList<DefaultRoute>> readRoutes = () => [];
            Func<bool> recovery = () => false;

            using var diag = (Form)Activator.CreateInstance(Type("DiagnosticsDialog"), Internal, null,
                [new Settings(), null, null, events, displayDelegate, refreshDelegate, readRoutes, recovery, dark, null], null)!;
            _ = diag.Handle;
            Require(Descendants(diag).OfType<TabControl>().Single().TabPages.Count == 2, "DiagnosticsDialog tabs are incomplete.");

            if (dark && !string.IsNullOrWhiteSpace(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                diag.StartPosition = FormStartPosition.Manual;
                diag.Location = new Point(-32000, -32000);
                diag.Show();
                SaveFormShot(diag, Path.Combine(captureDir, "diagnostics-dark.png"));
                diag.Hide();
            }
        }
    }

    private static string StubDisplayName<T>(T _) => "Adapter";
    private static Task<T> StubRefresh<T>() => Task.FromResult(default(T)!);

    private static void SettingsDialog()
    {
        var dialogType = Type("SettingsDialog");
        var captureDir = Environment.GetEnvironmentVariable("NETSWITCH_CAPTURE_DIR");
        foreach (var dark in new[] { true, false })
        {
            using var dialog = (Form)Activator.CreateInstance(dialogType, Internal, null, [new Settings(), true, dark], null)!;
            var controls = Descendants(dialog).ToArray();
            var startupChecked = (bool)dialogType.GetProperty("StartWithWindows", Internal)!.GetValue(dialog)!;
            Require(startupChecked, "The startup setting did not reflect the supplied state.");
            Require(controls.OfType<TabControl>().Single().TabPages.Count == 4, "Settings tabs are incomplete.");

            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                dialog.StartPosition = FormStartPosition.Manual;
                dialog.Location = new Point(-32000, -32000);
                dialog.Show();
                SaveFormShot(dialog, Path.Combine(captureDir, dark ? "settings-dark.png" : "settings-light.png"));
                dialog.Hide();
            }

            dialogType.GetMethod("ApplyPreset", Internal)!.Invoke(dialog, ["UltraStable"]);
            dialogType.GetProperty("IntervalSecondsValue", Internal)!.SetValue(dialog, 6);
            dialogType.GetMethod("Save", Internal)!.Invoke(dialog, null);
            var updated = (Settings?)dialogType.GetProperty("Value", Internal)!.GetValue(dialog);
            Require(dialog.DialogResult == DialogResult.OK && updated?.IntervalSeconds == 6 && updated.CooldownSeconds == 60,
                "Settings did not validate and stage.");
        }
    }

    private static void PortableConfig()
    {
        var prefs = Type("Preferences");
        var local = new Settings { Mode = Mode.Priority, ManualAdapterId = "local-1", Priority = ["local-1", "local-2"], TimeoutMs = 2500 };
        local.Adapters["local-1"] = new("Home Fiber", false, true);

        var exported = (Settings)prefs.GetMethod("ExportPortable", Internal)!.Invoke(null, [local with { TimeoutMs = 4200, CooldownSeconds = 50 }])!;
        Require(exported.ManualAdapterId is null && exported.Priority.Count == 0 && exported.Adapters.Count == 0,
            "ExportPortable did not strip device-specific adapter mappings.");
        Require(exported.TimeoutMs == 4200 && exported.CooldownSeconds == 50,
            "ExportPortable did not preserve portable monitoring settings.");

        var merged = (Settings)prefs.GetMethod("MergeImported", Internal)!.Invoke(null, [local, exported])!;
        Require(merged.TimeoutMs == 4200 && merged.CooldownSeconds == 50,
            "MergeImported did not apply imported portable settings.");
        Require(merged.Mode == Mode.Priority && merged.ManualAdapterId == "local-1" &&
            merged.Priority.SequenceEqual(local.Priority) && merged.Adapters["local-1"].Alias == "Home Fiber",
            "MergeImported did not preserve local device adapter mappings.");
    }

    private static void TrayFlyoutTest()
    {
        var adapterType = Type("Adapter");
        var readoutType = Type("Readout");
        var snapshotType = Type("MonitorSnapshot");
        var themePaletteType = Type("ThemePalette");
        var flyoutType = Type("TrayFlyout");

        object MakeAdapter(string id, string name, string netName, string kind, uint idx, bool up, string ip, string gw, uint ifMetric) =>
            Activator.CreateInstance(adapterType, id, name, netName, kind, idx, up, true,
                new[] { IPAddress.Parse(ip) }, new[] { IPAddress.Parse("1.1.1.1") },
                up ? new[] { new DefaultRoute(new(id, 2, gw), 1, ifMetric, false) } : Array.Empty<DefaultRoute>())!;

        var a1 = MakeAdapter("11111111-1111-1111-1111-111111111111", "Ethernet", "Office Fiber", "Ethernet", 13, true, "192.168.1.100", "192.168.1.1", 5);
        var a2 = MakeAdapter("22222222-2222-2222-2222-222222222222", "Wi-Fi", "Mirax 5G", "Wi-Fi", 11, true, "192.168.0.3", "192.168.0.1", 55);
        var a3 = MakeAdapter("33333333-3333-3333-3333-333333333333", "Ethernet 3", "USB Hotspot", "USB tethering", 10, true, "10.204.10.2", "10.204.10.1", 55);

        var q1 = new Quality(new("11111111-1111-1111-1111-111111111111", 94, 12, 0, 0, 6), Health.Excellent, 28.4, 0, 2.1, 46.8, true, true, true, false);
        var q2 = new Quality(new("22222222-2222-2222-2222-222222222222", 79, 8, 0, 0, 6), Health.Good, 74.2, 0, 8.4, 18.5, true, true, true, false);
        var q3 = new Quality(new("33333333-3333-3333-3333-333333333333", 52, 0, 0, 2, 6), Health.Poor, 435.0, 33.3, 48.2, 1.2, false, true, true, false);

        double?[] hist1 = [34, 31, 29, 32, 27, 26, 30, 28, 25, 29, 27, 28, 31, 26, 28];
        var t1 = new TrafficSnapshot(2_450_000, 310_000, 148_000_000, 24_000_000);
        var readouts = Array.CreateInstance(readoutType, 3);
        readouts.SetValue(Activator.CreateInstance(readoutType, a1, q1, Array.Empty<ProbeEndpointSnapshot>(), hist1, t1), 0);
        readouts.SetValue(Activator.CreateInstance(readoutType, a2, q2, Array.Empty<ProbeEndpointSnapshot>(), new double?[] { 70, 75, 74 }, null), 1);
        readouts.SetValue(Activator.CreateInstance(readoutType, a3, q3, Array.Empty<ProbeEndpointSnapshot>(), new double?[] { 410, 440, 435 }, null), 2);

        var preferred = new Dictionary<int, uint[]> { [2] = [38] };
        var snap = Activator.CreateInstance(snapshotType, readouts, "11111111-1111-1111-1111-111111111111",
            "Proxy/TUN overlay active; managing physical egress priority.", preferred, true, true);

        var displayDelegateType = typeof(Func<,>).MakeGenericType(adapterType, typeof(string));
        var displayMethod = typeof(Program).GetMethod(nameof(AdapterNetName), Internal)!.MakeGenericMethod(adapterType);
        var displayDelegate = Delegate.CreateDelegate(displayDelegateType, displayMethod);
        Func<string, bool> isExcluded = _ => false;
        Action noop = () => { };
        Action<Mode> noopMode = _ => { };
        Action<string> noopId = _ => { };

        using var flyout = (Form)Activator.CreateInstance(flyoutType, Internal, null,
            [displayDelegate, isExcluded, noop, noopMode, noopId, noop, noop, noop, noop, noop, null, null], null)!;
        _ = flyout.Handle;

        var applyTheme = flyoutType.GetMethod("ApplyTheme", Internal)!;
        var updateState = flyoutType.GetMethod("UpdateState", Internal)!;
        var forMethod = themePaletteType.GetMethod("For", Internal)!;
        var captureDir = Environment.GetEnvironmentVariable("NETSWITCH_CAPTURE_DIR");

        foreach (var dark in new[] { true, false })
        {
            applyTheme.Invoke(flyout, [forMethod.Invoke(null, [dark])]);
            updateState.Invoke(flyout, [snap, Mode.SmartAuto, true, false, false, false]);
            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                flyout.Location = new Point(-32000, -32000);
                flyout.Opacity = 1;
                flyout.Show();
                SaveFormShot(flyout, Path.Combine(captureDir, dark ? "tray-flyout-dark.png" : "tray-flyout-light.png"));
                flyout.Hide();
            }
        }
    }

    private static string AdapterNetName<T>(T adapter)
    {
        var prop = typeof(T).GetProperty("NetworkName") ?? typeof(T).GetProperty("Name");
        return prop?.GetValue(adapter)?.ToString() ?? "Adapter";
    }

    private static void MiniWidgetTest()
    {
        var widgetType = Type("MiniWidget");
        var themePaletteType = Type("ThemePalette");
        Action noop = () => { };
        using var widget = (Form)Activator.CreateInstance(widgetType, Internal, null, [noop, noop, noop], null)!;
        _ = widget.Handle;
        var applyTheme = widgetType.GetMethod("ApplyTheme", Internal)!;
        var updateDisplay = widgetType.GetMethod("UpdateDisplay", Internal)!;
        var forMethod = themePaletteType.GetMethod("For", Internal)!;
        var traffic = new TrafficSnapshot(2_450_000, 310_000, 148_000_000, 24_000_000);
        var captureDir = Environment.GetEnvironmentVariable("NETSWITCH_CAPTURE_DIR");

        foreach (var dark in new[] { true, false })
        {
            applyTheme.Invoke(widget, [forMethod.Invoke(null, [dark])]);
            updateDisplay.Invoke(widget, ["Office Fiber", Health.Excellent, false, 28.4, traffic]);
            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                widget.Location = new Point(-32000, -32000);
                widget.Show();
                SaveFormShot(widget, Path.Combine(captureDir, dark ? "mini-widget-dark.png" : "mini-widget-light.png"));
                widget.Hide();
            }
        }
    }

    private static void V2UiComponentsTest()
    {
        var stepperType = Type("FluentStepper");
        using var stepper = (Control)Activator.CreateInstance(stepperType, Internal, null, [], null)!;
        stepperType.GetProperty("Minimum", Internal)!.SetValue(stepper, 2m);
        stepperType.GetProperty("Maximum", Internal)!.SetValue(stepper, 60m);
        stepperType.GetProperty("Value", Internal)!.SetValue(stepper, 100m);
        Require((decimal)stepperType.GetProperty("Value", Internal)!.GetValue(stepper)! == 60m, "FluentStepper did not clamp to Maximum.");

        var captureDir = Environment.GetEnvironmentVariable("NETSWITCH_CAPTURE_DIR");
        var themePaletteType = Type("ThemePalette");
        var forMethod = themePaletteType.GetMethod("For", Internal)!;

        // Capture Settings Monitoring tab (FluentSteppers + fixed section headings)
        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            Directory.CreateDirectory(captureDir);
            using var settingsDlg = (Form)Activator.CreateInstance(Type("SettingsDialog"), Internal, null, [new Settings(), false, true], null)!;
            var tabCtrl = Descendants(settingsDlg).OfType<TabControl>().First();
            tabCtrl.SelectedIndex = 1; // Monitoring & Failover
            settingsDlg.StartPosition = FormStartPosition.Manual;
            settingsDlg.Location = new Point(-32000, -32000);
            settingsDlg.Show();
            SaveFormShot(settingsDlg, Path.Combine(captureDir, "settings-monitoring-dark.png"));
            tabCtrl.SelectedIndex = 2; // Features & Automation
            SaveFormShot(settingsDlg, Path.Combine(captureDir, "settings-features-dark.png"));
            settingsDlg.Hide();
        }

        // InsightsDialog in Dark & Light
        var adapterType = Type("Adapter");
        var displayDelegateType = typeof(Func<,>).MakeGenericType(adapterType, typeof(string));
        var displayMethod = typeof(Program).GetMethod(nameof(AdapterNetName), Internal)!.MakeGenericMethod(adapterType);
        var displayDelegate = Delegate.CreateDelegate(displayDelegateType, displayMethod);
        var usage = new UsageHistoryStore();
        var apps = new AppUsageStore();
        var uptime = new UptimeTracker();
        var now = DateTimeOffset.UtcNow;
        usage.Record("eth", "Office Fiber", 240_000_000, 45_000_000, now);
        apps.Record("eth", "Office Fiber", "chrome", 145_000_000, 18_000_000, now);
        apps.Record("eth", "Office Fiber", "FlClash", 62_000_000, 21_000_000, now);
        apps.Record("eth", "Office Fiber", "Discord", 33_000_000, 6_000_000, now);
        uptime.Record("eth", Health.Excellent, true, now);
        var gwDict = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), Type("GatewayCheckResult")))!;
        var cpDict = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), Type("CaptivePortalResult")))!;
        var eventsList = Activator.CreateInstance(typeof(List<>).MakeGenericType(Type("SwitchEvent")))!;

        foreach (var dark in new[] { true, false })
        {
            using var insights = (Form)Activator.CreateInstance(Type("InsightsDialog"), Internal, null,
                [new Settings(), null, usage, apps, uptime, gwDict, cpDict, null, eventsList, displayDelegate, dark, null], null)!;
            _ = insights.Handle;
            if (dark && !string.IsNullOrWhiteSpace(captureDir))
            {
                insights.StartPosition = FormStartPosition.Manual;
                insights.Location = new Point(-32000, -32000);
                insights.Show();
                SaveFormShot(insights, Path.Combine(captureDir, "insights-dark.png"));
                insights.Hide();
            }
        }

        // SwitchToast (verify second ShowSwitch updates undo callback — regression test)
        var undoCalled = 0;
        Action firstUndo = () => undoCalled = 1;
        Action secondUndo = () => undoCalled = 2;
        using var toast = (Form)Activator.CreateInstance(Type("SwitchToast"), Internal, null, [firstUndo], null)!;
        _ = toast.Handle;
        var toastShow = Type("SwitchToast").GetMethod("ShowSwitch", Internal)!;
        Type("SwitchToast").GetMethod("ApplyTheme", Internal)!.Invoke(toast, [forMethod.Invoke(null, [true])]);
        toastShow.Invoke(toast, ["Backup LTE", "Office Fiber offline", 10, firstUndo]);
        toastShow.Invoke(toast, ["USB Hotspot", "Backup LTE degraded", 10, secondUndo]);
        var undoBtn = Descendants(toast).First(c => c.Text.StartsWith("Undo", StringComparison.Ordinal));
        typeof(Control).GetMethod("OnClick", Internal)!.Invoke(undoBtn, [EventArgs.Empty]);
        Require(undoCalled == 2, $"SwitchToast invoked stale undo callback ({undoCalled}).");
        toast.Hide();

        // Live x64 Windows ProcessTrafficMonitor P/Invoke verification (GetExtendedTcpTable / GetExtendedUdpTable / GetProcessIoCounters)
        var ptmType = Type("ProcessTrafficMonitor");
        var ptm = Activator.CreateInstance(ptmType, nonPublic: true)!;
        var attrMethod = ptmType.GetMethod("AttributeTraffic", Internal)!;
        var attributed = (Dictionary<string, (long Rx, long Tx)>)attrMethod.Invoke(ptm, [100_000L, 25_000L])!;
        Require(attributed.Count > 0, "ProcessTrafficMonitor returned no attributed traffic.");
        var sumRx = attributed.Values.Sum(v => v.Rx);
        var sumTx = attributed.Values.Sum(v => v.Tx);
        Require(Math.Abs(sumRx - 100_000L) <= attributed.Count && Math.Abs(sumTx - 25_000L) <= attributed.Count,
            $"ProcessTrafficMonitor totals drifted: Rx={sumRx}, Tx={sumTx}.");

        // Dual tray icon styles (Brand + Dot vs Status Color background)
        var createTray = Type("BrandIcons").GetMethod("CreateTrayIcon", Internal)!;
        using var brandIcon = (Icon)createTray.Invoke(null, [Color.FromArgb(16, 185, 129), false])!;
        using var statusIcon = (Icon)createTray.Invoke(null, [Color.FromArgb(16, 185, 129), true])!;
        Require(brandIcon.Width == 32 && statusIcon.Width == 32, "Tray icons did not render at 32x32.");
        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            using var b1 = brandIcon.ToBitmap(); b1.Save(Path.Combine(captureDir, "tray-icon-brand.png"));
            using var b2 = statusIcon.ToBitmap(); b2.Save(Path.Combine(captureDir, "tray-icon-status.png"));
        }
    }

    private static void DownloadManagerTest()
    {
        // 1. Live local HTTP Range server (TcpListener on 127.0.0.1:0 — zero URL ACL needed)
        var payload = new byte[1_200_000];
        Random.Shared.NextBytes(payload);
        var expectedHash = Convert.ToHexString(SHA256.HashData(payload));

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        var serverTask = Task.Run(async () =>
        {
            while (!serverCts.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(serverCts.Token); }
                catch { break; }
                _ = Task.Run(async () =>
                {
                    using var c = client;
                    await using var stream = c.GetStream();
                    using var reader = new StreamReader(stream, System.Text.Encoding.ASCII, leaveOpen: true);
                    var reqLine = await reader.ReadLineAsync(serverCts.Token);
                    if (string.IsNullOrEmpty(reqLine)) return;
                    var isHead = reqLine.StartsWith("HEAD ", StringComparison.OrdinalIgnoreCase);
                    long? rStart = null, rEnd = null;
                    while (true)
                    {
                        var line = await reader.ReadLineAsync(serverCts.Token);
                        if (string.IsNullOrEmpty(line)) break;
                        if (line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase))
                        {
                            var parts = line["Range: bytes=".Length..].Trim().Split('-');
                            if (long.TryParse(parts[0], out var s)) rStart = s;
                            if (parts.Length > 1 && long.TryParse(parts[1], out var e)) rEnd = e;
                        }
                    }

                    byte[] header;
                    if (rStart.HasValue)
                    {
                        var start = Math.Clamp(rStart.Value, 0, payload.Length - 1);
                        var end = rEnd.HasValue ? Math.Clamp(rEnd.Value, start, payload.Length - 1) : payload.Length - 1;
                        var len = end - start + 1;
                        header = System.Text.Encoding.ASCII.GetBytes(
                            $"HTTP/1.1 206 Partial Content\r\nAccept-Ranges: bytes\r\nContent-Range: bytes {start}-{end}/{payload.Length}\r\nContent-Length: {len}\r\nContent-Disposition: attachment; filename=\"sample-archive.zip\"\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(header, serverCts.Token);
                        if (!isHead) await stream.WriteAsync(payload.AsMemory((int)start, (int)len), serverCts.Token);
                    }
                    else
                    {
                        header = System.Text.Encoding.ASCII.GetBytes(
                            $"HTTP/1.1 200 OK\r\nAccept-Ranges: bytes\r\nContent-Length: {payload.Length}\r\nContent-Disposition: attachment; filename=\"sample-archive.zip\"\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(header, serverCts.Token);
                        if (!isHead) await stream.WriteAsync(payload, serverCts.Token);
                    }
                    await stream.FlushAsync(serverCts.Token);
                }, serverCts.Token);
            }
        });

        var tempDir = Directory.CreateTempSubdirectory("NetSwitch-dl-test-");
        try
        {
            var adapterType = Type("Adapter");
            var mgrType = Type("MultiWanDownloadManager");
            var listAdapterType = typeof(IReadOnlyList<>).MakeGenericType(adapterType);
            var getAdaptersType = typeof(Func<>).MakeGenericType(listAdapterType);
            var emptyAdapters = Array.CreateInstance(adapterType, 0);
            var getAdaptersDel = Delegate.CreateDelegate(getAdaptersType,
                typeof(Program).GetMethod(nameof(ReturnEmptyAdapters), Internal)!.MakeGenericMethod(adapterType));
            Func<Settings> getSettings = () => new Settings();

            using var manager = (IDisposable)Activator.CreateInstance(mgrType, Internal, null, [getAdaptersDel, getSettings, false], null)!;
            var enqueue = mgrType.GetMethod("Enqueue", Internal)!;
            var getWorker = mgrType.GetMethod("GetWorkerTask", Internal)!;
            var sysId = (string)mgrType.GetField("SystemAdapterId", Internal)!.GetValue(null)!;

            var url = $"http://127.0.0.1:{port}/sample-archive.zip";
            var item = enqueue.Invoke(manager, [url, tempDir.FullName, "sample-archive.zip", new[] { sysId }, 4, 0.0, true, 128L * 1024])!;
            var itemId = (string)item.GetType().GetProperty("Id")!.GetValue(item)!;
            var worker = (Task)getWorker.Invoke(manager, [itemId])!;
            Require(worker.Wait(TimeSpan.FromSeconds(15)), "Multi-WAN HTTP Range download timed out.");

            var status = (DownloadStatus)item.GetType().GetProperty("Status")!.GetValue(item)!;
            var destPath = (string)item.GetType().GetProperty("DestinationPath")!.GetValue(item)!;
            var blocks = (DownloadBlock[])item.GetType().GetProperty("Blocks")!.GetValue(item)!;
            Require(status == DownloadStatus.Completed && File.Exists(destPath), $"Download did not complete cleanly (status={status}).");
            Require(blocks.Length >= 4, $"Expected multi-block download (>=4 blocks), got {blocks.Length}.");
            var actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(destPath)));
            Require(actualHash == expectedHash, "Downloaded multi-block file SHA-256 mismatch.");

            // 2. Render & capture DownloadManagerDialog, NewDownloadDialog, and DownloadSuggestToast
            var captureDir = Environment.GetEnvironmentVariable("NETSWITCH_CAPTURE_DIR");
            var displayDelegateType = typeof(Func<,>).MakeGenericType(adapterType, typeof(string));
            var displayDelegate = Delegate.CreateDelegate(displayDelegateType,
                typeof(Program).GetMethod(nameof(AdapterNetName), Internal)!.MakeGenericMethod(adapterType));

            foreach (var dark in new[] { true, false })
            {
                using var dlDlg = (Form)Activator.CreateInstance(Type("DownloadManagerDialog"), Internal, null,
                    [manager, getAdaptersDel, displayDelegate, new Settings(), dark], null)!;
                _ = dlDlg.Handle;
                if (!string.IsNullOrWhiteSpace(captureDir))
                {
                    Directory.CreateDirectory(captureDir);
                    dlDlg.StartPosition = FormStartPosition.Manual;
                    dlDlg.Location = new Point(-32000, -32000);
                    dlDlg.Show();
                    SaveFormShot(dlDlg, Path.Combine(captureDir, dark ? "downloads-dark.png" : "downloads-light.png"));
                    dlDlg.Hide();
                }
            }

            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                var themePalette = Type("ThemePalette").GetMethod("For", Internal)!.Invoke(null, [true])!;
                using var newDlg = (Form)Activator.CreateInstance(Type("NewDownloadDialog"), Internal, null,
                    [emptyAdapters, displayDelegate, new Settings(), themePalette, "https://github.com/example/release/download/v2.1/installer.exe"], null)!;
                newDlg.StartPosition = FormStartPosition.Manual;
                newDlg.Location = new Point(-32000, -32000);
                newDlg.Show();
                SaveFormShot(newDlg, Path.Combine(captureDir, "new-download-dark.png"));
                newDlg.Hide();

                using var suggestToast = (Form)Activator.CreateInstance(Type("DownloadSuggestToast"), Internal, null, [], null)!;
                var showSuggest = Type("DownloadSuggestToast").GetMethod("ShowSuggestion", Internal)!;
                Action<DownloadLinkSuggestion> noopSuggest = _ => { };
                showSuggest.Invoke(suggestToast, [
                    new DownloadLinkSuggestion("https://cdn.example.com/ubuntu-24.04.iso", "ubuntu-24.04.iso", DownloadCategory.DiskImages),
                    2, "Office Fiber + Mirax 5G", noopSuggest, noopSuggest
                ]);
                suggestToast.Location = new Point(-32000, -32000);
                SaveFormShot(suggestToast, Path.Combine(captureDir, "download-suggest-dark.png"));
                suggestToast.Hide();
            }
        }
        finally
        {
            serverCts.Cancel();
            listener.Stop();
            try { serverTask.Wait(1000); } catch { }
            try { tempDir.Delete(recursive: true); } catch { }
        }
    }

    private static void V22SoundPopupAndFocusTest()
    {
        // 1. Validate new Settings ranges in Preferences.Validate
        var validate = Type("Preferences").GetMethod("Validate", Internal)!;
        void ExpectInvalid(Settings s)
        {
            try { validate.Invoke(null, [s]); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException) { return; }
            throw new InvalidOperationException("Expected InvalidDataException for invalid v2.2 setting.");
        }
        ExpectInvalid(new Settings { SoundVolumePercent = -1 });
        ExpectInvalid(new Settings { SoundVolumePercent = 101 });
        ExpectInvalid(new Settings { DisconnectSound = "InvalidSound" });
        ExpectInvalid(new Settings { PopupPosition = "MiddleNowhere" });
        ExpectInvalid(new Settings { PopupSize = "Giant" });
        ExpectInvalid(new Settings { PopupScalePercent = 50 });
        ExpectInvalid(new Settings { PopupScalePercent = 200 });
        var validV22 = new Settings { DisconnectSound = "AlertPulse", SoundVolumePercent = 85, PopupPosition = "TopCenter", PopupSize = "Large", PopupScalePercent = 125 };
        Require(Equals(validate.Invoke(null, [validV22]), validV22), "Valid v2.2 settings were rejected.");

        // 2. SoundCue WAV synthesis & volume scaling
        var soundCue = Type("SoundCue");
        var buildWav = soundCue.GetMethod("BuildWaveBytes", Internal)!;
        var scaleWav = soundCue.GetMethod("ScalePcm16Wav", Internal)!;
        foreach (var preset in new[] { "SoftChime", "DoubleBeep", "AlertPulse", "RadarPing", "UrgentTone" })
        {
            var wav = (byte[])buildWav.Invoke(null, [preset, 80])!;
            Require(wav.Length > 44 && wav[0] == 'R' && wav[1] == 'I' && wav[8] == 'W' && wav[9] == 'A',
                $"SoundCue preset '{preset}' did not produce valid RIFF/WAVE header.");
        }
        Require(((byte[])buildWav.Invoke(null, ["None", 80])!).Length == 0, "None sound should produce empty bytes.");
        Require(((byte[])buildWav.Invoke(null, ["SoftChime", 0])!).Length == 0, "Zero volume should produce empty bytes.");

        static int PeakAmplitude(byte[] wav)
        {
            var max = 0;
            for (var i = 44; i + 1 < wav.Length; i += 2)
                max = Math.Max(max, Math.Abs((int)BitConverter.ToInt16(wav, i)));
            return max;
        }
        var quietWav = (byte[])buildWav.Invoke(null, ["DoubleBeep", 25])!;
        var loudWav = (byte[])buildWav.Invoke(null, ["DoubleBeep", 100])!;
        Require(PeakAmplitude(loudWav) > PeakAmplitude(quietWav) * 3,
            $"Volume scaling did not increase amplitude enough (quiet={PeakAmplitude(quietWav)}, loud={PeakAmplitude(loudWav)}).");
        var scaledHalf = (byte[])scaleWav.Invoke(null, [loudWav, 0.5])!;
        Require(scaledHalf is not null && PeakAmplitude(scaledHalf) < PeakAmplitude(loudWav) * 0.6,
            "ScalePcm16Wav did not scale 16-bit PCM samples.");

        // 3. PopupPlacement presets, size scaling & non-overlapping offset
        var placement = Type("PopupPlacement");
        var computeLoc = placement.GetMethod("ComputeLocation", Internal)!;
        var area = new Rectangle(0, 0, 1920, 1080);
        var sz = new Size(368, 82);
        var br = (Point)computeLoc.Invoke(null, [area, sz, new Settings { PopupPosition = "BottomRight" }, 16, null])!;
        var tl = (Point)computeLoc.Invoke(null, [area, sz, new Settings { PopupPosition = "TopLeft" }, 16, null])!;
        var tc = (Point)computeLoc.Invoke(null, [area, sz, new Settings { PopupPosition = "TopCenter" }, 16, null])!;
        Require(tl.X < tc.X && tc.X < br.X && tl.Y < br.Y, "PopupPlacement presets did not compute distinct positions.");
        var avoid = new Rectangle(br, sz);
        var shifted = (Point)computeLoc.Invoke(null, [area, sz, new Settings { PopupPosition = "BottomRight" }, 16, avoid])!;
        Require(!new Rectangle(shifted, sz).IntersectsWith(avoid), "PopupPlacement did not avoid overlapping another visible popup.");

        // 4. Non-focus-stealing verification (WS_EX_NOACTIVATE + live GetForegroundWindow check)
        const int WsExNoActivate = 0x08000000;
        const int GwlExStyle = -20;
        using var host = new Form { Text = "FocusHost", Size = new Size(260, 120), StartPosition = FormStartPosition.Manual, Location = new Point(60, 60), ShowInTaskbar = false };
        host.Show();
        host.Activate();
        Application.DoEvents();
        var fgBefore = GetForegroundWindow();

        Action noop = () => { };
        using var toast = (Form)Activator.CreateInstance(Type("SwitchToast"), Internal, null, [noop], null)!;
        var cfgToast = Type("SwitchToast").GetMethod("ConfigureLayout", Internal)!;
        var showToast = Type("SwitchToast").GetMethod("ShowSwitch", Internal)!;
        cfgToast.Invoke(toast, [new Settings { PopupPosition = "BottomRight", PopupScalePercent = 85 }, null, null]);
        var smallW = toast.Width;
        cfgToast.Invoke(toast, [new Settings { PopupPosition = "BottomRight", PopupScalePercent = 130 }, null, null]);
        var largeW = toast.Width;
        Require(largeW > smallW + 80, $"SwitchToast did not scale with PopupScalePercent ({smallW} vs {largeW}).");
        showToast.Invoke(toast, ["Wi-Fi", "Offline failover", 10, noop]);
        Application.DoEvents();
        Require((GetWindowLongPtr(toast.Handle, GwlExStyle).ToInt64() & WsExNoActivate) != 0, "SwitchToast is missing WS_EX_NOACTIVATE.");
        Require(GetForegroundWindow() != toast.Handle, "SwitchToast stole foreground focus!");
        if (fgBefore == host.Handle) Require(GetForegroundWindow() == host.Handle, "Host window lost focus when SwitchToast appeared!");
        toast.Hide();

        using var suggest = (Form)Activator.CreateInstance(Type("DownloadSuggestToast"), Internal, null, [], null)!;
        var showSuggest = Type("DownloadSuggestToast").GetMethod("ShowSuggestion", Internal)!;
        Action<DownloadLinkSuggestion> noopDl = _ => { };
        showSuggest.Invoke(suggest, [new DownloadLinkSuggestion("https://example.com/a.zip", "a.zip", DownloadCategory.Compressed), 2, "Ethernet + Wi-Fi", noopDl, noopDl]);
        Application.DoEvents();
        Require((GetWindowLongPtr(suggest.Handle, GwlExStyle).ToInt64() & WsExNoActivate) != 0, "DownloadSuggestToast is missing WS_EX_NOACTIVATE.");
        Require(GetForegroundWindow() != suggest.Handle, "DownloadSuggestToast stole foreground focus!");
        suggest.Hide();

        using var widget = (Form)Activator.CreateInstance(Type("MiniWidget"), Internal, null, [noop, noop, noop], null)!;
        Type("MiniWidget").GetMethod("SetUserVisible", Internal)!.Invoke(widget, [true]);
        Application.DoEvents();
        Require((GetWindowLongPtr(widget.Handle, GwlExStyle).ToInt64() & WsExNoActivate) != 0, "MiniWidget is missing WS_EX_NOACTIVATE.");
        Require(GetForegroundWindow() != widget.Handle, "MiniWidget stole foreground focus!");
        widget.Hide();
        host.Hide();
    }

    private static void V22PersianUiTest()
    {
        var prevLang = Strings.CurrentLanguage;
        var captureDir = Environment.GetEnvironmentVariable("NETSWITCH_CAPTURE_DIR");
        try
        {
            Strings.CurrentLanguage = "فارسی";
            var faSettings = new Settings { Language = "فارسی", Theme = "Dark" };

            // SettingsDialog in Persian
            using var settingsDlg = (Form)Activator.CreateInstance(Type("SettingsDialog"), Internal, null, [faSettings, false, true], null)!;
            var tabs = Descendants(settingsDlg).OfType<TabControl>().Single();
            Require(settingsDlg.Text == "تنظیمات NetSwitch", $"SettingsDialog title not localized: {settingsDlg.Text}");
            Require(tabs.TabPages[0].Text == "عمومی و پروفایل‌ها" && tabs.TabPages[2].Text == "امکانات و خودکارسازی",
                $"SettingsDialog tabs not localized: {tabs.TabPages[0].Text}, {tabs.TabPages[2].Text}");
            Require(tabs.ItemSize.Width * tabs.TabCount <= tabs.Width + 16,
                $"FluentTabControl tabs overflow dialog width ({tabs.ItemSize.Width}x{tabs.TabCount} > {tabs.Width}).");

            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                settingsDlg.StartPosition = FormStartPosition.Manual;
                settingsDlg.Location = new Point(-32000, -32000);
                tabs.SelectedIndex = 0;
                settingsDlg.Show();
                SaveFormShot(settingsDlg, Path.Combine(captureDir, "settings-persian-general.png"));
                tabs.SelectedIndex = 2;
                SaveFormShot(settingsDlg, Path.Combine(captureDir, "settings-persian-features.png"));
                settingsDlg.Hide();
            }

            // Dashboard in Persian
            var profile = Activator.CreateInstance(Type("Soak"), Path.Combine(Path.GetTempPath(), "NetSwitch-fa-unstarted.json"), 5);
            var dashType = Type("Dashboard");
            using var dash = (Form)Activator.CreateInstance(dashType, Internal, null, [true, false, false, profile], null)!;
            _ = dash.Handle;
            var dashSettings = (Settings)dashType.GetField("settings", Internal)!.GetValue(dash)!;
            dashSettings.Language = "فارسی";
            dashSettings.Theme = "Dark";
            dashType.GetMethod("Theme", Internal)!.Invoke(dash, null);
            var grid = Descendants(dash).OfType<DataGridView>().Single();
            Require(grid.Columns["Network"]!.HeaderText == "شبکه" && grid.Columns["Route"]!.HeaderText == "مسیر",
                $"Dashboard columns not localized: {grid.Columns["Network"]!.HeaderText}");
            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                dash.StartPosition = FormStartPosition.Manual;
                dash.Location = new Point(-32000, -32000);
                dash.ClientSize = new Size(1220, 700);
                dash.Show();
                SaveFormShot(dash, Path.Combine(captureDir, "dashboard-persian-dark.png"));
                dash.Hide();
            }
            var tray = (NotifyIcon)dashType.GetField("tray", Internal)!.GetValue(dash)!;
            tray.ContextMenuStrip!.Items[^1].PerformClick();

            // HistoryDialog & DiagnosticsDialog & InsightsDialog in Persian
            var switchEventType = Type("SwitchEvent");
            var events = Activator.CreateInstance(typeof(List<>).MakeGenericType(switchEventType))!;
            using var hist = (Form)Activator.CreateInstance(Type("HistoryDialog"), Internal, null, [events, null, true], null)!;
            Require(hist.Text == "تاریخچه سوییچ‌ها", $"HistoryDialog title not localized: {hist.Text}");

            var adapterType = Type("Adapter");
            var displayDelegate = Delegate.CreateDelegate(typeof(Func<,>).MakeGenericType(adapterType, typeof(string)),
                typeof(Program).GetMethod(nameof(AdapterNetName), Internal)!.MakeGenericMethod(adapterType));
            var gwDict = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), Type("GatewayCheckResult")))!;
            var cpDict = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), Type("CaptivePortalResult")))!;
            using var insights = (Form)Activator.CreateInstance(Type("InsightsDialog"), Internal, null,
                [faSettings, null, new UsageHistoryStore(), new AppUsageStore(), new UptimeTracker(), gwDict, cpDict, null, events, displayDelegate, true, null], null)!;
            Require(insights.Text == "ابزارها و تحلیل شبکه NetSwitch", $"InsightsDialog title not localized: {insights.Text}");

            // SwitchToast in Persian
            Action noop = () => { };
            using var toast = (Form)Activator.CreateInstance(Type("SwitchToast"), Internal, null, [noop], null)!;
            Type("SwitchToast").GetMethod("ShowSwitch", Internal)!.Invoke(toast, ["Wi-Fi", "Offline failover", 10, noop]);
            var undoBtn = Descendants(toast).First(c => c.Text.StartsWith("بازگشت", StringComparison.Ordinal));
            Require(undoBtn is not null, "SwitchToast Undo button not localized to Persian.");
            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                toast.Location = new Point(-32000, -32000);
                SaveFormShot(toast, Path.Combine(captureDir, "switch-toast-persian-dark.png"));
            }
            toast.Hide();
        }
        finally
        {
            Strings.CurrentLanguage = prevLang;
        }
    }

    private static void V23UpdaterScheduleAndNamingTest()
    {
        // 1. Preferences.Validate for ScheduleRule
        var validate = Type("Preferences").GetMethod("Validate", Internal)!;
        var validRule = new ScheduleRule("s1", "Nightly", true, "02:00", "07:00", [0, 6], "eth-1", "Home Fiber", true);
        var validSettings = new Settings { Schedules = [validRule], UpdateSourceUrl = "mirax/NetSwitch" };
        Require(Equals(validate.Invoke(null, [validSettings]), validSettings), "Valid schedule settings were rejected.");

        foreach (var bad in new[]
        {
            new Settings { Schedules = [validRule with { StartTime = "25:99" }] },
            new Settings { Schedules = [validRule with { EndTime = "99:00" }] },
            new Settings { Schedules = [validRule with { DaysOfWeek = [9] }] },
            new Settings { Schedules = [validRule with { AdapterId = "" }] }
        })
        {
            var threw = false;
            try { validate.Invoke(null, [bad]); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException) { threw = true; }
            Require(threw, "Invalid ScheduleRule should have failed validation.");
        }

        // 2. AppUpdater local ZIP staging & script generation (isolated temp dir)
        var tempDir = Directory.CreateTempSubdirectory("NetSwitch-upd-test-");
        try
        {
            var zipPath = Path.Combine(tempDir.FullName, "NetSwitch-2.9.0-win-x64.zip");
            var stagingDir = Path.Combine(tempDir.FullName, "staging");
            using (var archive = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("NetSwitch.exe");
                using var es = entry.Open();
                var mockPe = new byte[128];
                mockPe[0] = (byte)'M';
                mockPe[1] = (byte)'Z';
                es.Write(mockPe);
            }

            var updaterType = Type("AppUpdater");
            var stageMethod = updaterType.GetMethod("StageFromLocalFileAsync", Internal, [typeof(string), typeof(string), typeof(long), typeof(CancellationToken)])!;
            var stageTask = (Task)stageMethod.Invoke(null, [zipPath, stagingDir, 64L, CancellationToken.None])!;
            stageTask.GetAwaiter().GetResult();
            var staged = stageTask.GetType().GetProperty("Result")!.GetValue(stageTask)!;
            var stagedVer = (string)staged.GetType().GetProperty("Version")!.GetValue(staged)!;
            var stagedExe = (string)staged.GetType().GetProperty("StagedExePath")!.GetValue(staged)!;
            Require(stagedVer == "2.9.0" && File.Exists(stagedExe), $"Staged update mismatch: ver={stagedVer}");

            var script = (string)updaterType.GetMethod("BuildApplyScript", Internal)!.Invoke(null, [12345, stagedExe, @"C:\Apps\NetSwitch.exe", "--handoff --arm"])!;
            Require(script.Contains("$pidToWait = 12345") && script.Contains(".bak") && script.Contains("--handoff --arm"),
                "Generated update apply script is missing expected safety steps.");

            // 2b. Real loopback HTTP E2E test of AppUpdater.StageFromReleaseAsync (verifies download.zip is never self-deleted)
            var zipBytes = File.ReadAllBytes(zipPath);
            var zipHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(zipBytes));
            using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var serverTask = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var reqBuf = new byte[1024];
                _ = await stream.ReadAsync(reqBuf);
                var header = System.Text.Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: application/zip\r\nContent-Length: {zipBytes.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header);
                await stream.WriteAsync(zipBytes);
                await stream.FlushAsync();
            });
            var relInfo = new UpdateReleaseInfo("2.9.0", $"http://127.0.0.1:{port}/NetSwitch-2.9.0-win-x64.zip", zipHash, null, "NetSwitch-2.9.0-win-x64.zip", zipBytes.Length);
            var stageReleaseMethod = updaterType.GetMethod("StageFromReleaseAsync", Internal)!;
            var releaseTask = (Task)stageReleaseMethod.Invoke(null, [relInfo, null, CancellationToken.None])!;
            releaseTask.GetAwaiter().GetResult();
            serverTask.GetAwaiter().GetResult();
            var stagedRemote = releaseTask.GetType().GetProperty("Result")!.GetValue(releaseTask)!;
            var remoteExe = (string)stagedRemote.GetType().GetProperty("StagedExePath")!.GetValue(stagedRemote)!;
            Require(File.Exists(remoteExe), "StageFromReleaseAsync failed to stage downloaded ZIP.");

            // 2c. Verify StartupTaskManager.BuildTaskXml allows battery & unlimited runtime
            var taskXml = (string)Type("StartupTaskManager").GetMethod("BuildTaskXml", Internal)!
                .Invoke(null, [@"D:\Mi\NetSwitch 2.4\NetSwitch.exe", "S-1-5-21-123"])!;
            Require(taskXml.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>", StringComparison.Ordinal)
                && taskXml.Contains("<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>", StringComparison.Ordinal)
                && taskXml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", StringComparison.Ordinal)
                && taskXml.Contains("<RunLevel>HighestAvailable</RunLevel>", StringComparison.Ordinal)
                && taskXml.Contains("<Arguments>--tray --arm</Arguments>", StringComparison.Ordinal),
                "StartupTaskManager XML is missing battery/runtime/elevation settings.");
        }
        finally
        {
            try { tempDir.Delete(recursive: true); } catch { }
        }

        // 3. Render UpdateDialog, ScheduleDialog, and ConnectionNamesDialog in English & Persian
        var prevLang = Strings.CurrentLanguage;
        var captureDir = Environment.GetEnvironmentVariable("NETSWITCH_CAPTURE_DIR");
        try
        {
            var knownType = Type("KnownConnectionItem");
            var listKnownType = typeof(List<>).MakeGenericType(knownType);
            var knownList = Activator.CreateInstance(listKnownType)!;
            var addKnown = listKnownType.GetMethod("Add")!;
            addKnown.Invoke(knownList, [Activator.CreateInstance(knownType, "eth-1", "Home Fiber", "Ethernet", "Ethernet")]);
            addKnown.Invoke(knownList, [Activator.CreateInstance(knownType, "mob-1", "Irancell Nightly", "USB Hotspot", "USB tethering")]);
            var aliases = new Dictionary<string, string> { ["eth-1"] = "Home Fiber", ["mob-1"] = "Irancell Nightly" };
            var rules = new List<ScheduleRule> { new("s1", "Nightly Package", true, "02:00", "07:00", [], "mob-1", "Irancell Nightly", true) };

            foreach (var lang in new[] { "English", "فارسی" })
            {
                Strings.CurrentLanguage = lang;
                var suffix = lang == "فارسی" ? "persian" : "english";

                Action<string, bool, bool> noopSave = (_, _, _) => { };
                Action<string> noopApply = _ => { };
                var sampleRelease = new UpdateReleaseInfo("2.4.3", "https://example.com/NetSwitch-2.4.3-win-x64.zip", null,
                    "• Fixed UpdateDialog layout and rounded Fluent progress bar\r\n• Fixed Recovery Pending deadlock for offline/unplugged adapters",
                    "NetSwitch-2.4.3-win-x64.zip", 46437643);
                using var updDlg = (Form)Activator.CreateInstance(Type("UpdateDialog"), Internal, null,
                    ["", true, true, sampleRelease, true, noopSave, noopApply], null)!;
                _ = updDlg.Handle;
                if (lang == "فارسی") Require(updDlg.Text == "به‌روزرسانی NetSwitch", $"UpdateDialog not localized: {updDlg.Text}");
                var updToggles = Descendants(updDlg).Where(c => c.GetType().Name == "ToggleSwitch").ToArray();
                Require(updToggles.Length == 2 && Math.Abs(updToggles[0].Left - updToggles[1].Left) <= 1,
                    $"UpdateDialog toggles are misaligned: {updToggles.Length}");
                var notesBox = Descendants(updDlg).OfType<TextBox>().First(tb => tb.Multiline);
                updDlg.PerformLayout();
                Require(notesBox.Height >= 60, $"UpdateDialog release notes box is squished ({notesBox.Height}px).");

                // Verify SwitchToast.ShowUpdateCountdown is non-focus-stealing and clicking Later cancels auto-install
                var autoInstalled = false;
                var cancelled = false;
                Action noop = () => { };
                using var updToast = (Form)Activator.CreateInstance(Type("SwitchToast"), Internal, null, [noop], null)!;
                Type("SwitchToast").GetMethod("ShowUpdateCountdown", Internal)!.Invoke(updToast,
                    ["2.3.1", 10, new Settings(), (Action)(() => autoInstalled = true), (Action)(() => cancelled = true)]);
                var exStyle = GetWindowLongPtr(updToast.Handle, -20).ToInt64();
                Require((exStyle & 0x08000000L) != 0, "Update countdown toast must have WS_EX_NOACTIVATE.");
                var laterBtn = Descendants(updToast).OfType<Control>().First(c => c.Text.Contains("10", StringComparison.Ordinal));
                laterBtn.GetType().GetMethod("OnClick", Internal)!.Invoke(laterBtn, [EventArgs.Empty]);
                Require(cancelled && !autoInstalled, "Clicking Later on update countdown toast must cancel auto-install.");

                using var schedDlg = (Form)Activator.CreateInstance(Type("ScheduleDialog"), Internal, null,
                    [true, rules, knownList, true], null)!;
                _ = schedDlg.Handle;
                if (lang == "فارسی") Require(schedDlg.Text == "زمان‌بندی سوییچ اینترنت", $"ScheduleDialog not localized: {schedDlg.Text}");

                using var namesDlg = (Form)Activator.CreateInstance(Type("ConnectionNamesDialog"), Internal, null,
                    [knownList, aliases, true], null)!;
                _ = namesDlg.Handle;
                if (lang == "فارسی") Require(namesDlg.Text == "نام‌گذاری شبکه‌ها", $"ConnectionNamesDialog not localized: {namesDlg.Text}");

                if (!string.IsNullOrWhiteSpace(captureDir))
                {
                    Directory.CreateDirectory(captureDir);
                    foreach (var (form, name) in new (Form, string)[]
                    {
                        (updDlg, $"update-{suffix}.png"),
                        (schedDlg, $"schedule-{suffix}.png"),
                        (namesDlg, $"names-{suffix}.png")
                    })
                    {
                        form.StartPosition = FormStartPosition.Manual;
                        form.Location = new Point(-32000, -32000);
                        form.Show();
                        SaveFormShot(form, Path.Combine(captureDir, name));
                        form.Hide();
                    }
                }
            }
        }
        finally
        {
            Strings.CurrentLanguage = prevLang;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    private static IReadOnlyList<T> ReturnEmptyAdapters<T>() => Array.Empty<T>();

    private static Type Type(string name) => App.GetType($"NetSwitch.{name}", throwOnError: true)!;
    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

    private static void Require(bool expected, string message)
    {
        if (!expected) throw new InvalidOperationException(message);
    }

    private sealed class TestBlocked(string message) : Exception(message);
}
