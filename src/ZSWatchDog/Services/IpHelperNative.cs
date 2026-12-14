using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace ZSWatchDog.Services;

/// <summary>Read-only queries against the Windows routing table (iphlpapi.dll).</summary>
internal static class IpHelperNative
{
    private const int NoError = 0;
    private const ushort AfInet = 2;
    private const ushort AfInet6 = 23;

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int GetBestInterfaceEx(byte[] pDestAddr, out uint pdwBestIfIndex);

    /// <summary>
    /// Returns the index of the interface Windows would use to reach <paramref name="destination"/>,
    /// or <c>null</c> when there is no route. Only reads the routing table; sends nothing.
    /// </summary>
    public static uint? GetBestInterfaceIndex(IPAddress destination)
    {
        byte[] sockaddr = ToSockaddr(destination);
        try
        {
            return GetBestInterfaceEx(sockaddr, out uint index) == NoError ? index : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static byte[] ToSockaddr(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            // SOCKADDR_IN: family(2) port(2) addr(4) zero(8)
            var buffer = new byte[16];
            BinaryPrimitives.WriteUInt16LittleEndian(buffer, AfInet);
            bytes.CopyTo(buffer, 4);
            return buffer;
        }

        // SOCKADDR_IN6: family(2) port(2) flowinfo(4) addr(16) scope_id(4)
        var buffer6 = new byte[28];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer6, AfInet6);
        bytes.CopyTo(buffer6, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer6.AsSpan(24), (uint)address.ScopeId);
        return buffer6;
    }
}
