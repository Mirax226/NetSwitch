using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using NetSwitch.Core;

namespace NetSwitch;

internal static class Probes
{
    internal sealed record Endpoint(Uri Uri, IPAddress Address, IPAddress? Dns);
    internal sealed record ProbeResult(bool Tcp, bool Https, double Rtt, AddressFamily Family, string Detail);
    internal sealed record HealthOutcome(Cycle Cycle, ProbeEndpointSnapshot[] Endpoints);

    internal static Endpoint[] Endpoints(Settings settings) => settings.Targets.SelectMany(target =>
        new[] { Make(target.Url, target.IPv4, target.DnsIPv4), Make(target.Url, target.IPv6, target.DnsIPv6) })
        .OfType<Endpoint>().ToArray();

    internal static Endpoint[] RoutableEndpoints(Adapter adapter, Settings settings)
    {
        var hasGlobalV6 = WindowsNetwork.HasGlobalIPv6(adapter);
        return Endpoints(settings).Where(endpoint =>
            adapter.Routes.Any(route => route.Key.Family == (int)endpoint.Address.AddressFamily) &&
            (endpoint.Address.AddressFamily == AddressFamily.InterNetwork || hasGlobalV6)).ToArray();
    }

    internal static async Task<Cycle> Health(Adapter adapter, Settings settings, CancellationToken token) =>
        (await HealthDetailed(adapter, settings, token).ConfigureAwait(false)).Cycle;

    internal static async Task<HealthOutcome> HealthDetailed(Adapter adapter, Settings settings, CancellationToken token)
    {
        var hasGlobalV6 = WindowsNetwork.HasGlobalIPv6(adapter);
        var endpoints = RoutableEndpoints(adapter, settings);
        var dns = endpoints.Select(endpoint => endpoint.Dns).OfType<IPAddress>()
            .Concat(adapter.DnsServers)
            .Where(address => address.AddressFamily == AddressFamily.InterNetwork || hasGlobalV6)
            .Distinct().ToArray();
        var probes = Task.WhenAll(endpoints.Select(async endpoint =>
            (Endpoint: endpoint, Result: await Reach(adapter, endpoint, settings.TimeoutMs, token).ConfigureAwait(false))));
        var resolution = Task.WhenAll(dns.Select(address => Dns(adapter, address, settings.TimeoutMs, token)));
        await Task.WhenAll(probes, resolution).ConfigureAwait(false);
        var paired = await probes.ConfigureAwait(false);
        var results = paired.Select(item => item.Result).ToArray();
        var usableFamilies = results.Where(result => result.Https).Select(result => result.Family).ToHashSet();
        // A v4-only connection remains usable even if its router advertises a broken v6 default.
        var measured = results.Where(result => usableFamilies.Count == 0 || usableFamilies.Contains(result.Family)).ToArray();
        var cycle = new Cycle(
            measured.Length,
            measured.Count(result => result.Https),
            measured.Count(result => result.Https),
            (await resolution.ConfigureAwait(false)).Count(result => result),
            measured.Where(result => result.Https).Select(result => result.Rtt).ToArray(),
            results.Any(result => result.Https && result.Family == AddressFamily.InterNetwork),
            results.Any(result => result.Https && result.Family == AddressFamily.InterNetworkV6),
            DateTimeOffset.UtcNow);
        var snapshots = paired.Select(item => new ProbeEndpointSnapshot(
            item.Endpoint.Uri.ToString(),
            item.Endpoint.Address.ToString(),
            (int)item.Endpoint.Address.AddressFamily,
            item.Result.Tcp,
            item.Result.Https,
            item.Result.Rtt,
            item.Result.Detail)).ToArray();
        return new(cycle, snapshots);
    }

    internal static async Task<ProbeResult> Reach(Adapter adapter, Endpoint endpoint, int timeout, CancellationToken token,
        bool pin = true)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        double? elapsed = null;
        using var handler = Client(adapter, endpoint, rtt => elapsed = rtt, pin);
        using var client = new HttpClient(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint.Uri);
        request.Headers.ConnectionClose = true;
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                limit.Token).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            var ok = code < 500;
            return new(elapsed.HasValue, ok, elapsed.GetValueOrDefault(), endpoint.Address.AddressFamily,
                ok ? $"Authenticated HTTPS response {code}" : $"HTTPS server error {code}");
        }
        catch (Exception error) when (ProbeFailure(error))
        {
            token.ThrowIfCancellationRequested();
            return new(elapsed.HasValue, false, elapsed.GetValueOrDefault(), endpoint.Address.AddressFamily,
                error is OperationCanceledException ? $"Timed out after {timeout} ms" : error.GetBaseException().Message);
        }
    }

    internal static async Task<PublicIpInfo?> CheckPublicIp(Adapter? pinnedAdapter, Settings settings, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(Math.Max(4500, settings.TimeoutMs));
        try
        {
            var traceTarget = settings.Targets.FirstOrDefault(t => t.Url.Contains("cdn-cgi/trace", StringComparison.OrdinalIgnoreCase))
                ?? new ProbeTarget("https://www.cloudflare.com/cdn-cgi/trace", "104.16.124.96", "2606:4700::6810:7c60", "", "");
            if (pinnedAdapter is not null)
            {
                var endpoint = Make(traceTarget.Url, traceTarget.IPv4, "") ?? Make(traceTarget.Url, traceTarget.IPv6, "");
                if (endpoint is null) return null;
                using var handler = Client(pinnedAdapter, endpoint, pin: true);
                using var client = new HttpClient(handler);
                using var req = new HttpRequestMessage(HttpMethod.Get, endpoint.Uri);
                req.Headers.ConnectionClose = true;
                using var resp = await client.SendAsync(req, limit.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;
                var body = await resp.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
                return TraceParser.Parse(body);
            }
            else
            {
                using var handler = new SocketsHttpHandler
                {
                    UseProxy = true, UseCookies = false, AllowAutoRedirect = true,
                    PooledConnectionLifetime = TimeSpan.Zero, MaxConnectionsPerServer = 1
                };
                using var client = new HttpClient(handler);
                using var req = new HttpRequestMessage(HttpMethod.Get, traceTarget.Url);
                req.Headers.ConnectionClose = true;
                using var resp = await client.SendAsync(req, limit.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;
                var body = await resp.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
                return TraceParser.Parse(body);
            }
        }
        catch (Exception error) when (ProbeFailure(error)) { return null; }
    }

    internal static async Task<double?> Speed(Adapter adapter, Settings settings, bool ipv4, bool ipv6, CancellationToken token)
    {
        var url = settings.SpeedUrl.Replace("{bytes}", settings.SpeedBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var endpoint = (ipv4 ? Make(url, settings.SpeedIPv4, "") : null) ??
                       (ipv6 ? Make(url, settings.SpeedIPv6, "") : null);
        if (endpoint is null) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(Math.Max(6000, settings.TimeoutMs * 2));
        using var handler = Client(adapter, endpoint);
        using var client = new HttpClient(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint.Uri);
        request.Headers.ConnectionClose = true;
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, settings.SpeedBytes - 1);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                limit.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > settings.SpeedBytes) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            var transferTimer = Stopwatch.StartNew();
            var buffer = new byte[16384];
            var remaining = settings.SpeedBytes;
            while (remaining > 0)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), limit.Token)
                    .ConfigureAwait(false);
                if (count == 0) break;
                remaining -= count;
            }
            var consumed = settings.SpeedBytes - remaining;
            return consumed < Math.Min(settings.SpeedBytes, 8192) ? null :
                consumed * 8 / (Math.Max(0.01, transferTimer.Elapsed.TotalSeconds) * 1_000_000);
        }
        catch (Exception error) when (ProbeFailure(error)) { return null; }
    }

    private static async Task<bool> Dns(Adapter adapter, IPAddress address, int timeout, CancellationToken token) =>
        (await DnsTimedAsync(adapter, address, timeout, token).ConfigureAwait(false)).HasValue;

    internal static async Task<double?> DnsTimedAsync(Adapter adapter, IPAddress address, int timeout, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        byte[] query = [0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 7, 101, 120, 97, 109, 112, 108, 101,
            3, 99, 111, 109, 0, 0, 1, 0, 1];
        RandomNumberGenerator.Fill(query.AsSpan(0, 2));
        try
        {
            var sw = Stopwatch.StartNew();
            using var socket = await WindowsNetwork.Connect(adapter, address, 53, SocketType.Dgram, limit.Token)
                .ConfigureAwait(false);
            await socket.SendAsync(query.AsMemory(), SocketFlags.None, limit.Token).ConfigureAwait(false);
            var reply = new byte[512];
            var read = await socket.ReceiveAsync(reply.AsMemory(), SocketFlags.None, limit.Token).ConfigureAwait(false);
            sw.Stop();
            var ok = read >= query.Length && reply.AsSpan(0, 2).SequenceEqual(query.AsSpan(0, 2)) &&
                (reply[2] & 0x82) == 0x80 && (reply[3] & 0x0f) == 0 &&
                BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(6)) > 0 &&
                reply.AsSpan(12, query.Length - 12).SequenceEqual(query.AsSpan(12));
            return ok ? sw.Elapsed.TotalMilliseconds : null;
        }
        catch (Exception error) when (ProbeFailure(error))
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    internal static async Task<double?> TcpPingAsync(Adapter adapter, string hostOrIp, int port, int timeout, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try
        {
            IPAddress? address = IPAddress.TryParse(hostOrIp, out var parsed) ? parsed : null;
            if (address is null)
            {
                var resolved = await System.Net.Dns.GetHostAddressesAsync(hostOrIp, limit.Token).ConfigureAwait(false);
                address = resolved.FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork) ?? resolved.FirstOrDefault();
            }
            if (address is null) return null;
            var sw = Stopwatch.StartNew();
            using var socket = await WindowsNetwork.Connect(adapter, address, port, SocketType.Stream, limit.Token).ConfigureAwait(false);
            sw.Stop();
            return sw.Elapsed.TotalMilliseconds;
        }
        catch (Exception error) when (ProbeFailure(error))
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    internal static async Task<bool> VerifyDefault(Adapter adapter, Endpoint[] destinations, int timeout,
        bool overlayManaged = false, IRouteStore? store = null)
    {
        if (destinations.Length == 0) return false;
        if (overlayManaged && store is not null)
        {
            var routes = store.Read();
            var families = destinations.Select(endpoint => (int)endpoint.Address.AddressFamily).Distinct();
            foreach (var family in families)
            {
                var familyRoutes = routes.Where(route => route.Key.Family == family).ToArray();
                var leader = familyRoutes.MinBy(route => (ulong)route.InterfaceMetric + route.Metric);
                var ifLeader = familyRoutes.MinBy(route => route.InterfaceMetric);
                if (leader is null || leader.Key.AdapterId != adapter.Id ||
                    ifLeader is null || ifLeader.Key.AdapterId != adapter.Id)
                    return false;
            }
            return destinations.All(endpoint =>
                WindowsNetwork.Best(endpoint.Address, adapter.Index) is { } path &&
                path.Index == adapter.Index &&
                adapter.Addresses.Contains(path.Source));
        }

        if (!destinations.All(endpoint => WindowsNetwork.Best(endpoint.Address)?.Index == adapter.Index))
            return false;
        var connections = await Task.WhenAll(destinations.Select(endpoint =>
            Reach(adapter, endpoint, timeout, CancellationToken.None, pin: false))).ConfigureAwait(false);
        return connections.GroupBy(result => result.Family).All(group => group.Any(result => result.Https));
    }

    private static SocketsHttpHandler Client(Adapter adapter, Endpoint endpoint, Action<double>? connected = null, bool pin = true) =>
        new()
        {
            UseProxy = false,
            UseCookies = false,
            AllowAutoRedirect = false,
            MaxResponseDrainSize = 0,
            PooledConnectionLifetime = TimeSpan.Zero,
            MaxConnectionsPerServer = 1,
            EnableMultipleHttp2Connections = false,
            ConnectCallback = async (_, token) =>
            {
                var timer = Stopwatch.StartNew();
                var socket = await WindowsNetwork.Connect(adapter, endpoint.Address, endpoint.Uri.Port, SocketType.Stream, token, pin)
                    .ConfigureAwait(false);
                connected?.Invoke(timer.Elapsed.TotalMilliseconds);
                return new NetworkStream(socket, ownsSocket: true);
            }
        };

    private static Endpoint? Make(string url, string literal, string dns) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && IPAddress.TryParse(literal, out var address)
            ? new(uri, address, IPAddress.TryParse(dns, out var resolver) ? resolver : null) : null;

    private static bool ProbeFailure(Exception error) =>
        error is HttpRequestException or SocketException or OperationCanceledException or InvalidOperationException or IOException;
}
