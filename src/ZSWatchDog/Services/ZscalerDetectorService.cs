using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using Microsoft.Win32;
using ZSWatchDog.Models;

namespace ZSWatchDog.Services;

/// <summary>
/// Detects whether Zscaler is active, whether watched targets go through its tunnel,
/// and can forcibly stop Zscaler (Kill Switch).
/// </summary>
public sealed class ZscalerDetectorService
{
    private const string TunnelProcess = "ZSATunnel";
    private static readonly string[] AgentProcesses = ["ZSATray", "ZSAService", "ZSAUpdater"];
    private const string InternetSettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const int ErrorCancelled = 1223; // ERROR_CANCELLED: the user declined the UAC prompt.

    /// <summary>
    /// Resolved addresses are cached briefly so that a 3 s check interval does not
    /// hit DNS for every target on every tick.
    /// </summary>
    private static readonly TimeSpan DnsCacheDuration = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, (DateTime ResolvedAtUtc, IPAddress[] Addresses)> _dnsCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Evaluates the current Green / Yellow / Red state.</summary>
    public ZscalerDetectionResult DetectStatus()
    {
        var redReasons = new List<string>();

        if (IsProcessRunning(TunnelProcess))
        {
            redReasons.Add($"proces {TunnelProcess}");
        }

        string? adapter = FindActiveZscalerAdapter();
        if (adapter is not null)
        {
            redReasons.Add($"adaptér {adapter}");
        }

        if (redReasons.Count > 0)
        {
            return new ZscalerDetectionResult(ZscalerStatus.Red, redReasons);
        }

        var yellowReasons = new List<string>();
        foreach (string name in AgentProcesses)
        {
            if (IsProcessRunning(name))
            {
                yellowReasons.Add($"proces {name}");
            }
        }

        yellowReasons.AddRange(GetProxyIndicators());

        return yellowReasons.Count > 0
            ? new ZscalerDetectionResult(ZscalerStatus.Yellow, yellowReasons)
            : new ZscalerDetectionResult(ZscalerStatus.Green, []);
    }

    /// <summary>
    /// Passively classifies every watched target as going through the Zscaler tunnel, outside it,
    /// or undetermined. Only reads the TCP connection table, adapter list and routing table;
    /// nothing is blocked or sent (apart from the cached DNS lookups of the target names).
    /// </summary>
    /// <param name="watchedTargets">Targets as written in the configuration.</param>
    /// <param name="status">Zscaler state from <see cref="DetectStatus"/>.</param>
    public TargetsSnapshot AnalyzeTargets(IEnumerable<string> watchedTargets, ZscalerStatus status)
    {
        ArgumentNullException.ThrowIfNull(watchedTargets);

        NetworkView network = NetworkView.Capture();
        List<(IPAddress Local, IPAddress Remote)> connections = GetEstablishedConnections();
        bool hasTunnelAdapter = network.ZscalerAdapter is not null;

        var observations = new List<TargetObservation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawTarget in watchedTargets)
        {
            string host = NormalizeTarget(rawTarget);
            if (host.Length == 0 || !seen.Add(host))
            {
                continue;
            }

            observations.Add(AnalyzeTarget(host, status, hasTunnelAdapter, network, connections));
        }

        return new TargetsSnapshot(DateTime.Now, network.ZscalerAdapter, observations);
    }

    private TargetObservation AnalyzeTarget(
        string host,
        ZscalerStatus status,
        bool hasTunnelAdapter,
        NetworkView network,
        List<(IPAddress Local, IPAddress Remote)> connections)
    {
        HashSet<IPAddress> targetAddresses = ResolveTarget(host).Select(Canonicalize).ToHashSet();
        if (targetAddresses.Count == 0)
        {
            return new TargetObservation(host, TargetRoute.Undetermined, 0, [], [], "DNS preklad zlyhal");
        }

        var matching = connections.Where(c => targetAddresses.Contains(c.Remote)).ToList();

        List<NicInfo?> paths;
        List<string> addresses;
        string basis;
        if (matching.Count > 0)
        {
            paths = matching.Select(c => network.FindByLocalAddress(c.Local)).ToList();
            addresses = matching.Select(c => c.Remote.ToString()).Distinct().ToList();
            basis = "podľa aktívnych spojení";
        }
        else
        {
            // No live connection: ask the routing table which adapter the traffic would use.
            NicInfo? routed = targetAddresses
                .Select(IpHelperNative.GetBestInterfaceIndex)
                .Where(i => i is not null)
                .Select(i => network.FindByIndex(i!.Value))
                .FirstOrDefault(n => n is not null);
            paths = [routed];
            addresses = targetAddresses.Select(a => a.ToString()).Order(StringComparer.Ordinal).ToList();
            basis = "podľa smerovacej tabuľky (bez spojenia)";
        }

        List<string> adapters = paths
            .Select(p => p?.Name ?? "neznámy")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        int known = paths.Count(p => p is not null);
        int throughTunnel = paths.Count(p => p is { IsZscaler: true });

        (TargetRoute route, string note) = ClassifyRoute(status, hasTunnelAdapter, paths.Count, known, throughTunnel);
        note = note.Length == 0 ? basis : $"{note}; {basis}";

        return new TargetObservation(host, route, matching.Count, adapters, addresses, note);
    }

    /// <summary>
    /// Decides the route from the adapters seen for a target. Without a Zscaler virtual adapter
    /// (filter driver or PAC proxy mode) the adapter says nothing about Zscaler, so an active
    /// Zscaler then yields <see cref="TargetRoute.Undetermined"/> instead of a false "outside".
    /// </summary>
    internal static (TargetRoute Route, string Note) ClassifyRoute(
        ZscalerStatus status, bool hasTunnelAdapter, int total, int known, int throughTunnel)
    {
        if (!hasTunnelAdapter)
        {
            return status == ZscalerStatus.Green
                ? (TargetRoute.OutsideTunnel, "Zscaler nebeží")
                : (TargetRoute.Undetermined, "Zscaler beží bez virtuálneho adaptéra (filter driver / PAC proxy), trasu nemožno určiť");
        }

        if (known == 0)
        {
            return (TargetRoute.Undetermined, "adaptér sa nepodarilo určiť");
        }

        if (throughTunnel == total)
        {
            return (TargetRoute.ThroughTunnel, string.Empty);
        }

        if (throughTunnel == 0 && known == total)
        {
            return (TargetRoute.OutsideTunnel, string.Empty);
        }

        return (TargetRoute.Undetermined, $"cez tunel {throughTunnel} z {total} spojení");
    }

    /// <summary>
    /// Stops the Zscaler service and kills its processes through an elevated, hidden cmd.exe.
    /// Blocks until the command finishes (max. 60 s); call it off the UI thread.
    /// </summary>
    public KillResult KillZscaler()
    {
        const string command =
            "/c net stop ZSAService /y" +
            " & taskkill /F /IM ZSATray.exe /T" +
            " & taskkill /F /IM ZSATunnel.exe /T" +
            " & taskkill /F /IM ZSAService.exe /T" +
            " & taskkill /F /IM ZSAUpdater.exe /T";

        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = command,
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            CreateNoWindow = true,
        };

        try
        {
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return KillResult.Failed;
            }

            return process.WaitForExit(TimeSpan.FromSeconds(60)) ? KillResult.Completed : KillResult.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return KillResult.Cancelled;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine($"ZSWatchDog: Kill Switch failed: {ex}");
            return KillResult.Failed;
        }
    }

    /// <summary>
    /// Strips scheme, path, query and port from a configured target and returns the bare host or IP.
    /// </summary>
    internal static string NormalizeTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return string.Empty;
        }

        string value = target.Trim();

        foreach (string scheme in new[] { "https://", "http://" })
        {
            if (value.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            {
                value = value[scheme.Length..];
                break;
            }
        }

        int cut = value.IndexOfAny(['/', '?', '#']);
        if (cut >= 0)
        {
            value = value[..cut];
        }

        // Bracketed IPv6, optionally with a port: [2001:db8::1]:443
        if (value.StartsWith('['))
        {
            int end = value.IndexOf(']');
            return end > 1 ? value[1..end] : string.Empty;
        }

        // A bare IPv6 address contains several colons; keep it as is.
        if (IPAddress.TryParse(value, out _))
        {
            return value;
        }

        // host:port -> host
        int colon = value.IndexOf(':');
        if (colon >= 0 && colon == value.LastIndexOf(':'))
        {
            value = value[..colon];
        }

        return value.TrimEnd('.').ToLowerInvariant();
    }

    private IPAddress[] ResolveTarget(string host)
    {
        if (IPAddress.TryParse(host, out IPAddress? literal))
        {
            return [literal];
        }

        DateTime now = DateTime.UtcNow;
        if (_dnsCache.TryGetValue(host, out var cached) && now - cached.ResolvedAtUtc < DnsCacheDuration)
        {
            return cached.Addresses;
        }

        IPAddress[] addresses;
        try
        {
            addresses = Dns.GetHostAddresses(host);
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            Debug.WriteLine($"ZSWatchDog: DNS lookup for '{host}' failed: {ex.Message}");
            addresses = [];
        }

        _dnsCache[host] = (now, addresses);
        return addresses;
    }

    private static List<(IPAddress Local, IPAddress Remote)> GetEstablishedConnections()
    {
        var result = new List<(IPAddress Local, IPAddress Remote)>();
        try
        {
            foreach (TcpConnectionInformation connection in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
            {
                if (connection.State == TcpState.Established)
                {
                    result.Add((Canonicalize(connection.LocalEndPoint.Address), Canonicalize(connection.RemoteEndPoint.Address)));
                }
            }
        }
        catch (NetworkInformationException ex)
        {
            Debug.WriteLine($"ZSWatchDog: failed to enumerate TCP connections: {ex}");
        }

        return result;
    }

    /// <summary>Maps IPv4-mapped IPv6 addresses (::ffff:a.b.c.d) to plain IPv4 and drops the scope id.</summary>
    private static IPAddress Canonicalize(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId != 0)
        {
            return new IPAddress(address.GetAddressBytes());
        }

        return address;
    }

    private static bool IsProcessRunning(string processName)
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(processName);
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        bool running = processes.Length > 0;
        foreach (Process process in processes)
        {
            process.Dispose();
        }

        return running;
    }

    private static string? FindActiveZscalerAdapter() => NetworkView.Capture().ZscalerAdapter;

    private static bool IsZscalerAdapter(NetworkInterface nic) =>
        nic.Name.Contains("Zscaler", StringComparison.OrdinalIgnoreCase)
        || nic.Description.Contains("Zscaler", StringComparison.OrdinalIgnoreCase);

    private sealed record NicInfo(string Name, bool IsZscaler);

    /// <summary>Snapshot of the adapters that are up: interface index and local IPs to adapter.</summary>
    private sealed class NetworkView
    {
        private readonly Dictionary<uint, NicInfo> _byIndex = [];
        private readonly Dictionary<IPAddress, NicInfo> _byLocalAddress = [];

        public string? ZscalerAdapter { get; private set; }

        public NicInfo? FindByIndex(uint index) => _byIndex.GetValueOrDefault(index);

        public NicInfo? FindByLocalAddress(IPAddress address) => _byLocalAddress.GetValueOrDefault(address);

        public static NetworkView Capture()
        {
            var view = new NetworkView();
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }

                    var info = new NicInfo(nic.Name, IsZscalerAdapter(nic));
                    if (info.IsZscaler)
                    {
                        view.ZscalerAdapter ??= nic.Name;
                    }

                    IPInterfaceProperties properties = nic.GetIPProperties();
                    foreach (uint index in GetInterfaceIndexes(properties))
                    {
                        view._byIndex.TryAdd(index, info);
                    }

                    foreach (UnicastIPAddressInformation unicast in properties.UnicastAddresses)
                    {
                        view._byLocalAddress.TryAdd(Canonicalize(unicast.Address), info);
                    }
                }
            }
            catch (NetworkInformationException ex)
            {
                Debug.WriteLine($"ZSWatchDog: failed to enumerate network adapters: {ex}");
            }

            return view;
        }

        private static List<uint> GetInterfaceIndexes(IPInterfaceProperties properties)
        {
            var indexes = new List<uint>(2);
            try
            {
                if (properties.GetIPv4Properties() is { } v4)
                {
                    indexes.Add((uint)v4.Index);
                }
            }
            catch (NetworkInformationException)
            {
                // IPv4 is not enabled on this adapter.
            }

            try
            {
                if (properties.GetIPv6Properties() is { } v6)
                {
                    indexes.Add((uint)v6.Index);
                }
            }
            catch (NetworkInformationException)
            {
                // IPv6 is not enabled on this adapter.
            }

            return indexes;
        }
    }

    private static List<string> GetProxyIndicators()
    {
        var reasons = new List<string>();
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, writable: false);
            if (key is null)
            {
                return reasons;
            }

            if (key.GetValue("ProxyEnable") is int proxyEnable && proxyEnable == 1)
            {
                reasons.Add("ProxyEnable = 1");
            }

            if (key.GetValue("AutoConfigURL") is string pac
                && pac.Contains("zscaler", StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add("Zscaler PAC (AutoConfigURL)");
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            Debug.WriteLine($"ZSWatchDog: failed to read proxy settings: {ex}");
        }

        return reasons;
    }
}
