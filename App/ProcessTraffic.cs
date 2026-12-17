using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NetSwitch;

internal sealed class ProcessTrafficMonitor
{
    private readonly Dictionary<int, (string Name, long LastRead, long LastWrite)> processIo = [];

    /// <summary>
    /// Attributes real adapter RX/TX byte deltas proportionally across currently active
    /// networked Windows processes (TCP/UDP table PIDs weighted by per-process IO transfer deltas).
    /// Zero kernel drivers required.
    /// </summary>
    internal Dictionary<string, (long Rx, long Tx)> AttributeTraffic(long adapterDeltaRx, long adapterDeltaTx)
    {
        var result = new Dictionary<string, (long Rx, long Tx)>(StringComparer.OrdinalIgnoreCase);
        if (adapterDeltaRx <= 0 && adapterDeltaTx <= 0) return result;

        var activePids = EnumerateNetworkPids();
        if (activePids.Count == 0)
        {
            result["System"] = (adapterDeltaRx, adapterDeltaTx);
            return result;
        }

        var weights = new Dictionary<string, (double RxWeight, double TxWeight)>(StringComparer.OrdinalIgnoreCase);
        var seenPids = new HashSet<int>();

        foreach (var (pid, connCount) in activePids)
        {
            if (pid <= 4) continue;
            seenPids.Add(pid);
            if (!TrySampleProcess(pid, out var name, out var dRead, out var dWrite)) continue;

            // Combine actual IO transfer delta with a small active-connection baseline so quiet sockets still register.
            var rw = dRead + connCount * 64.0;
            var tw = dWrite + connCount * 32.0;
            if (weights.TryGetValue(name, out var prev))
                weights[name] = (prev.RxWeight + rw, prev.TxWeight + tw);
            else
                weights[name] = (rw, tw);
        }

        // Prune exited PIDs
        foreach (var oldPid in processIo.Keys.Where(p => !seenPids.Contains(p)).ToArray())
            processIo.Remove(oldPid);

        var totalRxW = weights.Values.Sum(v => v.RxWeight);
        var totalTxW = weights.Values.Sum(v => v.TxWeight);
        if (totalRxW <= 0 && totalTxW <= 0)
        {
            result["System"] = (adapterDeltaRx, adapterDeltaTx);
            return result;
        }

        foreach (var (name, (rw, tw)) in weights)
        {
            var rx = totalRxW > 0 ? (long)Math.Round(adapterDeltaRx * (rw / totalRxW)) : 0L;
            var tx = totalTxW > 0 ? (long)Math.Round(adapterDeltaTx * (tw / totalTxW)) : 0L;
            if (rx > 0 || tx > 0) result[name] = (rx, tx);
        }
        return result;
    }

    private bool TrySampleProcess(int pid, out string name, out long deltaRead, out long deltaWrite)
    {
        name = "";
        deltaRead = 0;
        deltaWrite = 0;
        try
        {
            using var proc = Process.GetProcessById(pid);
            name = proc.ProcessName;
            if (string.IsNullOrWhiteSpace(name)) return false;

            long readBytes = 0, writeBytes = 0;
            if (GetProcessIoCounters(proc.Handle, out var counters))
            {
                readBytes = (long)Math.Min(long.MaxValue, counters.ReadTransferCount);
                writeBytes = (long)Math.Min(long.MaxValue, counters.WriteTransferCount);
            }

            if (processIo.TryGetValue(pid, out var prev) && string.Equals(prev.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                deltaRead = readBytes >= prev.LastRead ? readBytes - prev.LastRead : 0;
                deltaWrite = writeBytes >= prev.LastWrite ? writeBytes - prev.LastWrite : 0;
            }
            processIo[pid] = (name, readBytes, writeBytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Dictionary<int, int> EnumerateNetworkPids()
    {
        var counts = new Dictionary<int, int>();
        CollectTcpPids(counts);
        CollectUdpPids(counts);
        return counts;
    }

    private static void CollectTcpPids(Dictionary<int, int> counts)
    {
        const int AfInet = 2;
        const int TcpTableOwnerPidAll = 5;
        var size = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
        if (size <= 0) return;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidAll, 0) != 0) return;
            var rowCount = Marshal.ReadInt32(buffer);
            var rowPtr = IntPtr.Add(buffer, 4);
            var rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();
            for (var i = 0; i < rowCount; i++)
            {
                var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(rowPtr);
                // State 5 = MIB_TCP_STATE_ESTAB
                if (row.State == 5 && row.OwningPid > 4)
                    counts[row.OwningPid] = counts.GetValueOrDefault(row.OwningPid) + 1;
                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static void CollectUdpPids(Dictionary<int, int> counts)
    {
        const int AfInet = 2;
        const int UdpTableOwnerPid = 1;
        var size = 0;
        _ = GetExtendedUdpTable(IntPtr.Zero, ref size, false, AfInet, UdpTableOwnerPid, 0);
        if (size <= 0) return;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buffer, ref size, false, AfInet, UdpTableOwnerPid, 0) != 0) return;
            var rowCount = Marshal.ReadInt32(buffer);
            var rowPtr = IntPtr.Add(buffer, 4);
            var rowSize = Marshal.SizeOf<MibUdpRowOwnerPid>();
            for (var i = 0; i < rowCount; i++)
            {
                var row = Marshal.PtrToStructure<MibUdpRowOwnerPid>(rowPtr);
                if (row.OwningPid > 4)
                    counts[row.OwningPid] = counts.GetValueOrDefault(row.OwningPid) + 1;
                rowPtr = IntPtr.Add(rowPtr, rowSize);
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public int OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibUdpRowOwnerPid
    {
        public uint LocalAddr;
        public uint LocalPort;
        public int OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(IntPtr pUdpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr hProcess, out IoCounters ioCounters);
}
