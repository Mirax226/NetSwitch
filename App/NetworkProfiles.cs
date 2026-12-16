using System.Runtime.InteropServices;

namespace NetSwitch;

internal static class NetworkProfiles
{
    internal static Dictionary<Guid, string> Read()
    {
        var names = new Dictionary<Guid, string>();
        object? manager = null;
        NetworkConnections? connections = null;
        try
        {
            manager = Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), throwOnError: true)!);
            connections = ((NetworkListManager)manager!).GetNetworkConnections();
            while (connections.Next(1, out var connection, out var count) == 0 && count == 1)
            {
                NetworkProfile? profile = null;
                try
                {
                    profile = connection.GetNetwork();
                    var name = profile.GetName();
                    if (!string.IsNullOrWhiteSpace(name)) names.TryAdd(connection.GetAdapterId(), name);
                }
                catch (Exception error) when (error is COMException or InvalidCastException or UnauthorizedAccessException) { }
                finally
                {
                    Release(profile);
                    Release(connection);
                }
            }
        }
        catch (Exception error) when (error is COMException or InvalidCastException or UnauthorizedAccessException) { } // Use the interface alias when Windows has no network profile.
        finally
        {
            Release(connections);
            Release(manager);
        }
        return names;
    }

    private static void Release(object? value)
    {
        if (value is not null) Marshal.ReleaseComObject(value);
    }

    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface NetworkListManager
    {
        [return: MarshalAs(UnmanagedType.Interface)] object GetNetworks(int flags);
        NetworkProfile GetNetwork(Guid id);
        NetworkConnections GetNetworkConnections();
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface NetworkConnections
    {
        [return: MarshalAs(UnmanagedType.Interface)] object GetNewEnum();
        [PreserveSig] int Next(uint requested, out NetworkConnection connection, out uint fetched);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface NetworkConnection
    {
        NetworkProfile GetNetwork();
        [return: MarshalAs(UnmanagedType.VariantBool)] bool GetIsConnectedToInternet();
        [return: MarshalAs(UnmanagedType.VariantBool)] bool GetIsConnected();
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface NetworkProfile
    {
        [return: MarshalAs(UnmanagedType.BStr)] string GetName();
    }
}
