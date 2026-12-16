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
            ("Windows settings dialog validates and stages changes", SettingsDialog)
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
        Require(table.Columns.Contains("Probe loss") && table.Columns.Contains("Route"), "Required dashboard columns are missing.");
        tray.ContextMenuStrip.Items[^1].PerformClick();
        Require(form.IsDisposed, "Exit did not close the dashboard.");
    }

    private static void SettingsDialog()
    {
        using var dialog = (Form)Activator.CreateInstance(Type("SettingsDialog"), Internal, null, [new Settings(), true, false], null)!;
        var controls = Descendants(dialog).ToArray();
        Require(controls.OfType<CheckBox>().Single().Checked, "The startup setting did not reflect the supplied state.");
        Require(controls.OfType<TabControl>().Single().TabPages.Count == 2, "Settings tabs are incomplete.");
        var choices = (Settings)controls.OfType<PropertyGrid>().Single().SelectedObject!;
        choices.IntervalSeconds = 6;
        Type("SettingsDialog").GetMethod("Save", Internal)!.Invoke(dialog, null);
        var updated = (Settings?)Type("SettingsDialog").GetProperty("Value", Internal)!.GetValue(dialog);
        Require(dialog.DialogResult == DialogResult.OK && updated?.IntervalSeconds == 6, "Settings did not validate and stage.");
    }

    private static Type Type(string name) => App.GetType($"NetSwitch.{name}", throwOnError: true)!;
    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

    private static void Require(bool expected, string message)
    {
        if (!expected) throw new InvalidOperationException(message);
    }

    private sealed class TestBlocked(string message) : Exception(message);
}
