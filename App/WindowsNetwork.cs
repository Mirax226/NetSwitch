using System.Buffers.Binary;
using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NetSwitch.Core;

namespace NetSwitch;

internal sealed record Adapter(string Id, string Name, string? NetworkName, string Kind, uint Index, bool Up, bool Physical,
    IPAddress[] Addresses, IPAddress[] DnsServers, DefaultRoute[] Routes)
{
    public bool Eligible => Physical && Up && Routes.Length > 0;
}

internal sealed class WindowsNetwork : IRouteStore
{
    internal static IReadOnlyList<Adapter> Discover(IReadOnlyList<DefaultRoute> defaults)
    {
        var found = new List<Adapter>();
        var profiles = NetworkProfiles.Read();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!Guid.TryParse(adapter.Id, out var guid) || ConvertInterfaceGuidToLuid(ref guid, out var luid) != 0 ||
                ConvertInterfaceLuidToIndex(ref luid, out var index) != 0) continue;
            var kind = adapter.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Wireless80211 => "Wi-Fi",
                NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => "Mobile broadband",
                _ when adapter.Description.Contains("RNDIS", StringComparison.OrdinalIgnoreCase) ||
                       adapter.Description.Contains("Remote NDIS", StringComparison.OrdinalIgnoreCase) ||
                       adapter.Description.Contains("USB Tether", StringComparison.OrdinalIgnoreCase) ||
                       adapter.Description.Contains("Apple Mobile Device", StringComparison.OrdinalIgnoreCase) ||
                       adapter.Description.Contains("Android", StringComparison.OrdinalIgnoreCase) ||
                       adapter.Description.Contains("USB Ethernet", StringComparison.OrdinalIgnoreCase) => "USB tethering",
                NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or
                    NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT =>
                    "Ethernet",
                _ => adapter.NetworkInterfaceType.ToString()
            };
            var row = new InterfaceRow { Luid = luid };
            var physical = GetIfEntry2(ref row) == 0 && (row.Flags & 1) != 0 &&
                adapter.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp) &&
                !new[]
                {
                    "VPN", "Tailscale", "WireGuard", "Wintun", "FlClash", "Clash", "Sing-Box", "SingBox",
                    "Mihomo", "Hiddify", "Nekoray", "WARP", "ZeroTier", "Hamachi", "Radmin", "NordLynx",
                    "Mullvad", "Proton", "OpenVPN", "Hyper-V", "vEthernet", "WSL", "TAP-Windows",
                    "VirtualBox", "VMware"
                }
                    .Any(label => adapter.Description.Contains(label, StringComparison.OrdinalIgnoreCase) ||
                        adapter.Name.Contains(label, StringComparison.OrdinalIgnoreCase));
            IPAddress[] addresses;
            IPAddress[] dns;
            try
            {
                var properties = adapter.GetIPProperties();
                addresses = properties.UnicastAddresses.Select(entry => entry.Address).ToArray();
                dns = properties.DnsAddresses.Where(address => !IPAddress.IsLoopback(address) &&
                    !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any)).Take(2).ToArray();
            }
            catch (NetworkInformationException) { addresses = []; dns = []; }
            var id = guid.ToString("D");
            found.Add(new(id, adapter.Name, profiles.GetValueOrDefault(guid), kind, index, adapter.OperationalStatus == OperationalStatus.Up,
                physical, addresses, dns, defaults.Where(route => route.Key.AdapterId == id).ToArray()));
        }
        return found;
    }

    internal static bool HasGlobalIPv6(Adapter adapter) =>
        adapter.Addresses.Any(ip =>
            ip.AddressFamily == AddressFamily.InterNetworkV6 &&
            !ip.IsIPv6LinkLocal &&
            !ip.IsIPv6SiteLocal &&
            !ip.IsIPv6Multicast &&
            !IPAddress.IsLoopback(ip) &&
            !ip.IsIPv4MappedToIPv6 &&
            (ip.GetAddressBytes()[0] & 0xe0) == 0x20);

    internal static Dictionary<string, (long Rx, long Tx)> ReadAllByteCounters()
    {
        var result = new Dictionary<string, (long Rx, long Tx)>(StringComparer.Ordinal);
        foreach (var iface in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!Guid.TryParse(iface.Id, out var guid)) continue;
            try
            {
                var stats = iface.GetIPStatistics();
                result[guid.ToString("D")] = (stats.BytesReceived, stats.BytesSent);
            }
            catch (Exception error) when (error is NetworkInformationException or PlatformNotSupportedException) { }
        }
        return result;
    }

    public IReadOnlyList<DefaultRoute> Read()
    {
        const uint ErrorNotFound = 1168;
        var dedup = new Dictionary<RouteKey, DefaultRoute>();
        foreach (var row in Rows())
        {
            var luid = row.InterfaceLuid;
            var guidCode = ConvertInterfaceLuidToGuid(ref luid, out var guid);
            if (guidCode == ErrorNotFound) continue;
            Check(guidCode);
            var entry = new IpInterface { Family = row.NextHop.Family, Luid = luid };
            var ifaceCode = GetIpInterfaceEntry(ref entry);
            if (ifaceCode == ErrorNotFound) continue;
            Check(ifaceCode);
            var key = new RouteKey(guid.ToString("D"), row.NextHop.Family, row.NextHop.ToAddress().ToString());
            var route = new DefaultRoute(key, row.Metric, entry.Metric, entry.UseAutomaticMetric != 0);
            if (!dedup.TryGetValue(key, out var existing) || route.Metric < existing.Metric)
                dedup[key] = route;
        }
        return dedup.Values.ToArray();
    }

    public InterfaceMetricState? ReadInterface(InterfaceKey key)
    {
        const uint ErrorNotFound = 1168;
        if (!Guid.TryParse(key.AdapterId, out var guid)) return null;
        var luidCode = ConvertInterfaceGuidToLuid(ref guid, out var luid);
        if (luidCode == ErrorNotFound) return null;
        Check(luidCode);
        var entry = new IpInterface { Family = (ushort)key.Family, Luid = luid };
        var ifaceCode = GetIpInterfaceEntry(ref entry);
        if (ifaceCode == ErrorNotFound) return null;
        Check(ifaceCode);
        return new InterfaceMetricState(entry.Metric, entry.UseAutomaticMetric != 0);
    }

    public void Replace(RouteChange change)
    {
        if (!Guid.TryParse(change.Key.AdapterId, out var guid)) throw new InvalidDataException("Invalid route interface.");
        Check(ConvertInterfaceGuidToLuid(ref guid, out var luid));
        var matches = Rows().Where(item => item.InterfaceLuid == luid &&
            item.NextHop.Family == change.Key.Family && item.NextHop.ToAddress().ToString() == change.Key.Gateway).ToArray();
        var row = matches.FirstOrDefault(item => item.Metric == change.Before);
        if (row.InterfaceLuid == 0)
            throw new InvalidOperationException("The selected default route changed.");
        row.Metric = change.After;
        Check(SetIpForwardEntry2(ref row));
    }

    public void ReplaceInterface(InterfaceChange change)
    {
        if (!Guid.TryParse(change.Key.AdapterId, out var guid)) throw new InvalidDataException("Invalid network interface.");
        Check(ConvertInterfaceGuidToLuid(ref guid, out var luid));
        var entry = new IpInterface { Family = (ushort)change.Key.Family, Luid = luid };
        Check(GetIpInterfaceEntry(ref entry));
        var isAuto = entry.UseAutomaticMetric != 0;
        if (change.Before.Automatic ? !isAuto : isAuto || entry.Metric != change.Before.Metric)
            throw new InvalidOperationException("The selected interface metric changed.");
        if (change.Key.Family == 2) entry.SitePrefixLength = 0;
        entry.UseAutomaticMetric = (byte)(change.After.Automatic ? 1 : 0);
        entry.Metric = change.After.Automatic ? 0u : change.After.Metric;
        Check(SetIpInterfaceEntry(ref entry));
    }

    internal static (uint Index, IPAddress Source, byte Prefix)? Best(IPAddress destination, uint index = 0)
    {
        var address = Sockaddr.From(destination);
        return GetBestRoute2(IntPtr.Zero, index, IntPtr.Zero, ref address, 0, out var route, out var source) == 0
            ? (route.InterfaceIndex, source.ToAddress(), route.PrefixLength) : null;
    }

    internal static async Task<Socket> Connect(Adapter adapter, IPAddress destination, int port,
        SocketType socketType, CancellationToken token, bool pin = true)
    {
        var route = Best(destination, pin ? adapter.Index : 0);
        if (route is null || route.Value.Index != adapter.Index || !adapter.Addresses.Contains(route.Value.Source))
            throw new InvalidOperationException("No route and source address on this interface.");
        var socket = new Socket(destination.AddressFamily, socketType,
            socketType == SocketType.Stream ? ProtocolType.Tcp : ProtocolType.Udp);
        try
        {
            // Winsock IP_UNICAST_IF uses network byte order for IPv4 and host order for IPv6.
            var ipv4 = destination.AddressFamily == AddressFamily.InterNetwork;
            var index = checked((int)adapter.Index);
            var expected = ipv4 ? IPAddress.HostToNetworkOrder(index) : index;
            var level = ipv4 ? SocketOptionLevel.IP : SocketOptionLevel.IPv6;
            const SocketOptionName UnicastInterface = (SocketOptionName)31;
            if (pin)
            {
                socket.SetSocketOption(level, UnicastInterface, expected);
                // Winsock reports the interface index in host byte order for both families.
                if ((int)socket.GetSocketOption(level, UnicastInterface)! != index)
                    throw new InvalidOperationException("Winsock did not confirm the requested outgoing interface.");
                socket.Bind(new IPEndPoint(route.Value.Source, 0));
            }
            await socket.ConnectAsync(new IPEndPoint(destination, port), token).ConfigureAwait(false);
            if (socket.LocalEndPoint is not IPEndPoint local || !local.Address.Equals(route.Value.Source))
                throw new InvalidOperationException("Winsock selected an unexpected source address.");
            return socket;
        }
        catch { socket.Dispose(); throw; }
    }

    private static List<ForwardRow> Rows()
    {
        Check(GetIpForwardTable2(0, out var buffer));
        try
        {
            var count = Marshal.ReadInt32(buffer);
            var length = Marshal.SizeOf<ForwardRow>();
            var result = new List<ForwardRow>();
            for (var i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<ForwardRow>(buffer + 8 + i * length);
                if (row.PrefixLength == 0 && row.NextHop.Family is 2 or 23) result.Add(row);
            }
            return result;
        }
        finally { FreeMibTable(buffer); }
    }

    private static void Check(uint code)
    {
        if (code != 0) throw new Win32Exception((int)code);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Sockaddr
    {
        internal ushort Family;
        private ushort port;
        private uint word0, word1, word2, word3, word4, scope;

        internal static Sockaddr From(IPAddress address)
        {
            var bytes = address.GetAddressBytes().AsSpan();
            var value = new Sockaddr { Family = (ushort)address.AddressFamily, port = 0 };
            if (bytes.Length == 4) value.word0 = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            else
            {
                value.word1 = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                value.word2 = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
                value.word3 = BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]);
                value.word4 = BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]);
                value.scope = (uint)address.ScopeId;
            }
            return value;
        }

        internal readonly IPAddress ToAddress()
        {
            if (Family == 2) return new IPAddress(word0);
            Span<byte> bytes = stackalloc byte[16];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, word1);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[4..], word2);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[8..], word3);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[12..], word4);
            return new IPAddress(bytes, scope);
        }
    }

    // Windows SDK: MIB_IPFORWARD_ROW2, MIB_IPINTERFACE_ROW and MIB_IF_ROW2.
    [StructLayout(LayoutKind.Explicit, Size = 104)]
    private struct ForwardRow
    {
        [FieldOffset(0)] internal ulong InterfaceLuid;
        [FieldOffset(8)] internal uint InterfaceIndex;
        [FieldOffset(40)] internal byte PrefixLength;
        [FieldOffset(44)] internal Sockaddr NextHop;
        [FieldOffset(84)] internal uint Metric;
    }

    [StructLayout(LayoutKind.Explicit, Size = 168)]
    private struct IpInterface
    {
        [FieldOffset(0)] internal ushort Family;
        [FieldOffset(8)] internal ulong Luid;
        [FieldOffset(44)] internal byte UseAutomaticMetric;
        [FieldOffset(144)] internal uint SitePrefixLength;
        [FieldOffset(148)] internal uint Metric;
    }

    [StructLayout(LayoutKind.Explicit, Size = 1352)]
    private struct InterfaceRow
    {
        [FieldOffset(0)] internal ulong Luid;
        [FieldOffset(1152)] internal byte Flags;
    }

    [DllImport("iphlpapi.dll")] private static extern uint GetIfEntry2(ref InterfaceRow row);
    [DllImport("iphlpapi.dll")] private static extern uint GetIpInterfaceEntry(ref IpInterface row);
    [DllImport("iphlpapi.dll")] private static extern uint SetIpInterfaceEntry(ref IpInterface row);
    [DllImport("iphlpapi.dll")] private static extern uint GetIpForwardTable2(ushort family, out IntPtr table);
    [DllImport("iphlpapi.dll")] private static extern void FreeMibTable(IntPtr table);
    [DllImport("iphlpapi.dll")] private static extern uint SetIpForwardEntry2(ref ForwardRow row);
    [DllImport("iphlpapi.dll")] private static extern uint GetBestRoute2(IntPtr luid, uint index, IntPtr source,
        ref Sockaddr destination, uint options, out ForwardRow route, out Sockaddr bestSource);
    [DllImport("iphlpapi.dll")] private static extern uint ConvertInterfaceGuidToLuid(ref Guid guid, out ulong luid);
    [DllImport("iphlpapi.dll")] private static extern uint ConvertInterfaceLuidToGuid(ref ulong luid, out Guid guid);
    [DllImport("iphlpapi.dll")] private static extern uint ConvertInterfaceLuidToIndex(ref ulong luid, out uint index);
}
