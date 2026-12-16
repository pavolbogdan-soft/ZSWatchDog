using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZSWatchDog.Services;

/// <summary>
/// Read-only list of the host names in the Windows DNS client cache (DnsGetCacheDataTable in dnsapi.dll,
/// the same data as <c>ipconfig /displaydns</c>). Used to find subdomains of a watched target that this
/// computer has recently resolved, e.g. <c>www.youtube.com</c> for <c>youtube.com</c>.
/// The function is not documented by Microsoft; any failure returns an empty list.
/// </summary>
internal static class DnsCacheNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DnsCacheEntry
    {
        public IntPtr Next;
        public IntPtr Name;       // PWSTR
        public ushort Type;
        public ushort DataLength;
        public uint Flags;
    }

    [DllImport("dnsapi.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DnsGetCacheDataTable(out IntPtr table);

    [DllImport("dnsapi.dll", ExactSpelling = true)]
    private static extern void DnsFree(IntPtr data, int freeType);

    private const int DnsFreeFlat = 0;

    /// <summary>Distinct lower-case host names currently in the DNS client cache.</summary>
    public static IReadOnlyList<string> GetCachedNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!DnsGetCacheDataTable(out IntPtr table) || table == IntPtr.Zero)
            {
                return [];
            }

            IntPtr current = table;
            int guard = 0;
            while (current != IntPtr.Zero && guard++ < 100_000)
            {
                DnsCacheEntry entry = Marshal.PtrToStructure<DnsCacheEntry>(current);
                if (entry.Name != IntPtr.Zero && Marshal.PtrToStringUni(entry.Name) is { Length: > 0 } name)
                {
                    names.Add(name.TrimEnd('.').ToLowerInvariant());
                    DnsFree(entry.Name, DnsFreeFlat);
                }

                IntPtr next = entry.Next;
                DnsFree(current, DnsFreeFlat);
                current = next;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            Debug.WriteLine($"ZSWatchDog: DNS cache not readable: {ex.Message}");
        }

        return [.. names];
    }
}
