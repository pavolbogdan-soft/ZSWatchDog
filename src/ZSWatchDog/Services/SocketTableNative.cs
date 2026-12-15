using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace ZSWatchDog.Services;

/// <summary>One row of the TCP table, including the process that owns the socket.</summary>
/// <param name="Local">Local address (IPv4-mapped IPv6 is not unmapped here).</param>
/// <param name="LocalPort">Local port.</param>
/// <param name="Remote">Remote address.</param>
/// <param name="RemotePort">Remote port.</param>
/// <param name="State">MIB_TCP_STATE value (see <see cref="SocketTableNative.TcpStateListen"/> and friends).</param>
/// <param name="ProcessId">Owning process id.</param>
internal readonly record struct TcpSocketRow(
    IPAddress Local, int LocalPort, IPAddress Remote, int RemotePort, int State, int ProcessId);

/// <summary>One bound UDP socket and the process that owns it (UDP has no remote address).</summary>
internal readonly record struct UdpSocketRow(IPAddress Local, int LocalPort, int ProcessId);

/// <summary>
/// Read-only access to the Windows TCP and UDP tables with the owning process id
/// (GetExtendedTcpTable / GetExtendedUdpTable). Needs no administrator rights; only reads.
/// </summary>
internal static class SocketTableNative
{
    public const int TcpStateListen = 2;
    public const int TcpStateEstablished = 5;

    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidAll = 5;
    private const int UdpTableOwnerPid = 1;
    private const int NoError = 0;
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int GetExtendedTcpTable(
        IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, int reserved);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int GetExtendedUdpTable(
        IntPtr pUdpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, int reserved);

    /// <summary>All TCP sockets (IPv4 and IPv6) with their owning process, or <c>null</c> when the table cannot be read.</summary>
    public static List<TcpSocketRow>? GetTcpTable()
    {
        try
        {
            byte[]? v4 = Query(isTcp: true, AfInet);
            byte[]? v6 = Query(isTcp: true, AfInet6);
            if (v4 is null && v6 is null)
            {
                return null;
            }

            var rows = new List<TcpSocketRow>();
            if (v4 is not null)
            {
                // MIB_TCPROW_OWNER_PID: state, localAddr, localPort, remoteAddr, remotePort, pid (6 x DWORD)
                ForEachRow(v4, 24, row => rows.Add(new TcpSocketRow(
                    new IPAddress(row.Slice(4, 4)),
                    Port(row.Slice(8, 4)),
                    new IPAddress(row.Slice(12, 4)),
                    Port(row.Slice(16, 4)),
                    BinaryPrimitives.ReadInt32LittleEndian(row),
                    BinaryPrimitives.ReadInt32LittleEndian(row.Slice(20, 4)))));
            }

            if (v6 is not null)
            {
                // MIB_TCP6ROW_OWNER_PID: localAddr[16], localScope, localPort, remoteAddr[16], remoteScope,
                // remotePort, state, pid
                ForEachRow(v6, 56, row => rows.Add(new TcpSocketRow(
                    new IPAddress(row.Slice(0, 16)),
                    Port(row.Slice(20, 4)),
                    new IPAddress(row.Slice(24, 16)),
                    Port(row.Slice(44, 4)),
                    BinaryPrimitives.ReadInt32LittleEndian(row.Slice(48, 4)),
                    BinaryPrimitives.ReadInt32LittleEndian(row.Slice(52, 4)))));
            }

            return rows;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>All bound UDP sockets (IPv4 and IPv6) with their owning process, or <c>null</c> on failure.</summary>
    public static List<UdpSocketRow>? GetUdpTable()
    {
        try
        {
            byte[]? v4 = Query(isTcp: false, AfInet);
            byte[]? v6 = Query(isTcp: false, AfInet6);
            if (v4 is null && v6 is null)
            {
                return null;
            }

            var rows = new List<UdpSocketRow>();
            if (v4 is not null)
            {
                // MIB_UDPROW_OWNER_PID: localAddr, localPort, pid
                ForEachRow(v4, 12, row => rows.Add(new UdpSocketRow(
                    new IPAddress(row.Slice(0, 4)),
                    Port(row.Slice(4, 4)),
                    BinaryPrimitives.ReadInt32LittleEndian(row.Slice(8, 4)))));
            }

            if (v6 is not null)
            {
                // MIB_UDP6ROW_OWNER_PID: localAddr[16], localScope, localPort, pid
                ForEachRow(v6, 28, row => rows.Add(new UdpSocketRow(
                    new IPAddress(row.Slice(0, 16)),
                    Port(row.Slice(20, 4)),
                    BinaryPrimitives.ReadInt32LittleEndian(row.Slice(24, 4)))));
            }

            return rows;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private delegate void RowHandler(ReadOnlySpan<byte> row);

    private static void ForEachRow(byte[] table, int rowSize, RowHandler handler)
    {
        int count = BinaryPrimitives.ReadInt32LittleEndian(table);
        for (int i = 0; i < count; i++)
        {
            int offset = 4 + (i * rowSize);
            if (offset + rowSize > table.Length)
            {
                break;
            }

            handler(table.AsSpan(offset, rowSize));
        }
    }

    /// <summary>Ports are stored in network byte order in the low 16 bits of a DWORD.</summary>
    private static int Port(ReadOnlySpan<byte> dword) => (dword[0] << 8) | dword[1];

    private static byte[]? Query(bool isTcp, int family)
    {
        // The table can grow between the size query and the read; retry a few times.
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int size = 0;
            int result = isTcp
                ? GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, TcpTableOwnerPidAll, 0)
                : GetExtendedUdpTable(IntPtr.Zero, ref size, false, family, UdpTableOwnerPid, 0);
            if (result != ErrorInsufficientBuffer && result != NoError)
            {
                return null;
            }

            size += 4096;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                result = isTcp
                    ? GetExtendedTcpTable(buffer, ref size, false, family, TcpTableOwnerPidAll, 0)
                    : GetExtendedUdpTable(buffer, ref size, false, family, UdpTableOwnerPid, 0);
                if (result == NoError)
                {
                    var copy = new byte[size];
                    Marshal.Copy(buffer, copy, 0, size);
                    return copy;
                }

                if (result != ErrorInsufficientBuffer)
                {
                    return null;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return null;
    }

    /// <summary>True for 127.0.0.0/8 and ::1 (after IPv4-mapped addresses were unmapped by the caller).</summary>
    public static bool IsLoopback(IPAddress address) => IPAddress.IsLoopback(address);

    /// <summary>True for 0.0.0.0 and ::.</summary>
    public static bool IsUnspecified(IPAddress address) =>
        address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
        (address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6 &&
         address.MapToIPv4().Equals(IPAddress.Any));
}
