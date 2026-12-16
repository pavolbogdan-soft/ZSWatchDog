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

    private readonly SystemProxyResolver _proxy = new();

    /// <summary>At most this many subdomains of one target are resolved and matched per check.</summary>
    private const int MaxRelatedNames = 25;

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
    /// or undetermined. Only reads the TCP/UDP tables, adapter list, routing table and proxy settings;
    /// nothing is blocked or sent (apart from the cached DNS lookups of the target names and, when a PAC
    /// script is configured, its download by WinHTTP, as the browsers do).
    /// </summary>
    /// <param name="watchedTargets">Targets as written in the configuration.</param>
    /// <param name="status">Zscaler state from <see cref="DetectStatus"/>.</param>
    public TargetsSnapshot AnalyzeTargets(IEnumerable<string> watchedTargets, ZscalerStatus status)
    {
        ArgumentNullException.ThrowIfNull(watchedTargets);

        NetworkView network = NetworkView.Capture();
        List<TcpSocketRow> sockets = GetTcpSockets();
        List<TcpSocketRow> established = sockets.Where(s => s.State == SocketTableNative.TcpStateEstablished).ToList();
        bool hasTunnelAdapter = network.ZscalerAdapter is not null;

        // Without a virtual adapter the adapter says nothing about Zscaler; collect other evidence instead.
        TunnelEvidence? evidence = !hasTunnelAdapter && status != ZscalerStatus.Green
            ? TunnelEvidence.Capture(sockets)
            : null;
        evidence?.MeasureCoverage(established);
        var processNames = new Dictionary<int, string>();
        IReadOnlyList<string> cachedNames = DnsCacheNative.GetCachedNames();

        var observations = new List<TargetObservation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawTarget in watchedTargets)
        {
            string host = NormalizeTarget(rawTarget);
            if (host.Length == 0 || !seen.Add(host))
            {
                continue;
            }

            observations.Add(AnalyzeTarget(host, status, hasTunnelAdapter, network, established, evidence, processNames, cachedNames));
        }

        return new TargetsSnapshot(DateTime.Now, network.ZscalerAdapter, observations);
    }

    private TargetObservation AnalyzeTarget(
        string host,
        ZscalerStatus status,
        bool hasTunnelAdapter,
        NetworkView network,
        List<TcpSocketRow> connections,
        TunnelEvidence? evidence,
        Dictionary<int, string> processNames,
        IReadOnlyList<string> cachedNames)
    {
        HashSet<IPAddress> targetAddresses = ResolveTarget(host).Select(Canonicalize).ToHashSet();

        // Browsers rarely talk to the bare domain (youtube.com -> www.youtube.com), so connections to
        // www. and to subdomains this computer has resolved recently count for the target too.
        List<string> relatedNames = RelatedNames(host, cachedNames);
        var connectionAddresses = new HashSet<IPAddress>(targetAddresses);
        var matchedNames = new List<string>();
        foreach (string name in relatedNames)
        {
            IPAddress[] resolved = ResolveTarget(name);
            if (resolved.Length > 0)
            {
                matchedNames.Add(name);
                connectionAddresses.UnionWith(resolved.Select(Canonicalize));
            }
        }

        if (targetAddresses.Count == 0)
        {
            if (connectionAddresses.Count == 0)
            {
                return new TargetObservation(host, TargetRoute.Undetermined, 0, [], [], "DNS preklad zlyhal");
            }

            targetAddresses = connectionAddresses;
        }

        // ZSATunnel's own sockets (redirected copies and its outgoing connections) are evidence, not app traffic.
        var matching = connections
            .Where(c => connectionAddresses.Contains(c.Remote) &&
                        (evidence is null || !evidence.TunnelProcessIds.Contains(c.ProcessId)))
            .ToList();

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

        TargetRoute route;
        string note;
        if (evidence is not null)
        {
            List<string> owners = matching.Select(c => ProcessName(c.ProcessId, processNames)).ToList();
            int intercepted = matching.Count(evidence.IsRedirected);
            var input = new NoAdapterInput(
                evidence.TunnelRunning,
                evidence.CloudConnections,
                evidence.UdpSockets,
                IsZscalerProxy(evidence, _proxy.Evaluate(host), out ProxyDecision proxy),
                proxy,
                targetAddresses.All(IsZpaSyntheticAddress),
                owners,
                evidence.RedirectMode,
                intercepted,
                matching.Count - intercepted,
                evidence.RedirectedAppConnections,
                evidence.InternetAppConnections,
                targetAddresses.All(IsLocalNetworkAddress),
                evidence.NotRedirectedProcessIds.Select(id => ProcessName(id, processNames)).ToList());
            (route, note) = ClassifyWithoutAdapter(input);
        }
        else
        {
            int known = paths.Count(p => p is not null);
            int throughTunnel = paths.Count(p => p is { IsZscaler: true });
            (route, note) = ClassifyRoute(status, hasTunnelAdapter, paths.Count, known, throughTunnel);
        }

        if (matchedNames.Count > 0)
        {
            basis += $"; vrátane {string.Join(", ", matchedNames.Take(5))}" +
                     (matchedNames.Count > 5 ? $" a ďalších ({matchedNames.Count - 5})" : string.Empty);
        }

        note = note.Length == 0 ? basis : $"{note}; {basis}";
        return new TargetObservation(host, route, matching.Count, adapters, addresses, note);
    }

    /// <summary>
    /// Names whose connections also count for <paramref name="host"/>: <c>www.</c> plus its subdomains found in
    /// the Windows DNS cache. None for IP addresses.
    /// </summary>
    internal static List<string> RelatedNames(string host, IReadOnlyList<string> cachedNames)
    {
        if (IPAddress.TryParse(host, out _))
        {
            return [];
        }

        string suffix = "." + host;
        var names = new List<string>();
        if (!host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            names.Add("www." + host);
        }

        names.AddRange(cachedNames
            .Where(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase));
        return names
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxRelatedNames)
            .ToList();
    }

    /// <summary>
    /// Decides the route from the adapters seen for a target when Zscaler is off or uses a virtual adapter.
    /// With Zscaler active but no virtual adapter, <see cref="ClassifyWithoutAdapter"/> is used instead.
    /// </summary>
    internal static (TargetRoute Route, string Note) ClassifyRoute(
        ZscalerStatus status, bool hasTunnelAdapter, int total, int known, int throughTunnel)
    {
        if (!hasTunnelAdapter)
        {
            return status == ZscalerStatus.Green
                ? (TargetRoute.OutsideTunnel, "Zscaler nebeží")
                : (TargetRoute.Undetermined, "Zscaler beží bez virtuálneho adaptéra, trasu nemožno určiť");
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

    /// <summary>Evidence about one target when Zscaler is active without a virtual adapter.</summary>
    /// <param name="TunnelRunning">ZSATunnel process is running.</param>
    /// <param name="CloudConnections">Established TCP connections of ZSATunnel to non-loopback addresses.</param>
    /// <param name="UdpSockets">UDP sockets of ZSATunnel bound to a non-loopback address (DTLS tunnel).</param>
    /// <param name="ZscalerProxy">The system proxy / PAC sends the target to a Zscaler proxy.</param>
    /// <param name="Proxy">Evaluated system proxy decision for the target.</param>
    /// <param name="ZpaAddress">All resolved addresses are in 100.64.0.0/10 (ZPA synthetic IPs).</param>
    /// <param name="DirectOwners">Processes (other than ZSATunnel) with a connection straight to the target's IP.</param>
    /// <param name="RedirectMode">
    /// The Zscaler WFP driver redirects connections to ZSATunnel (seen as ZSATunnel sockets on its listening
    /// port whose remote end is the original destination and the app's local port).
    /// </param>
    /// <param name="Intercepted">App connections to the target that have such a redirected ZSATunnel counterpart.</param>
    /// <param name="NotIntercepted">App connections to the target without a counterpart (not redirected by the driver).</param>
    /// <param name="RedirectedAppConnections">
    /// All app connections to internet addresses (any target) that the driver redirected to ZSATunnel right now.
    /// </param>
    /// <param name="InternetAppConnections">All app connections to internet addresses right now (not ZSATunnel's own).</param>
    /// <param name="LocalTarget">Every address of the target is in the local network (private, link-local).</param>
    /// <param name="NotRedirectedOwners">Processes with internet connections the driver did not redirect (one entry per connection).</param>
    internal sealed record NoAdapterInput(
        bool TunnelRunning,
        int CloudConnections,
        int UdpSockets,
        bool ZscalerProxy,
        ProxyDecision Proxy,
        bool ZpaAddress,
        IReadOnlyList<string> DirectOwners,
        bool RedirectMode = false,
        int Intercepted = 0,
        int NotIntercepted = 0,
        int RedirectedAppConnections = 0,
        int InternetAppConnections = 0,
        bool LocalTarget = false,
        IReadOnlyList<string>? NotRedirectedOwners = null);

    /// <summary>
    /// Classifies a target while Zscaler is active without a virtual adapter (Z-Tunnel 2.0 filter driver,
    /// local proxy or PAC). Only says "through" or "outside" when the evidence supports it; otherwise
    /// returns <see cref="TargetRoute.Undetermined"/> with the reason, because a driver-level tunnel
    /// cannot be observed from user mode without administrator rights.
    /// </summary>
    internal static (TargetRoute Route, string Note) ClassifyWithoutAdapter(NoAdapterInput input)
    {
        string owners = DescribeOwners(input.DirectOwners);

        if (!input.TunnelRunning)
        {
            // Yellow: agent processes or proxy settings, but no tunnel process.
            return input.Proxy.Kind switch
            {
                _ when input.ZscalerProxy =>
                    (TargetRoute.ThroughTunnel, $"{ProxyText(input.Proxy)} smeruje cieľ na Zscaler proxy"),
                ProxyDecisionKind.Proxy =>
                    (TargetRoute.Undetermined, $"{ProxyText(input.Proxy)} smeruje cieľ na iný proxy než Zscaler"),
                ProxyDecisionKind.Unknown =>
                    (TargetRoute.Undetermined, $"ZSATunnel nebeží; {ProxyText(input.Proxy)} sa nepodarilo vyhodnotiť"),
                _ => (TargetRoute.OutsideTunnel, $"ZSATunnel nebeží; {ProxyText(input.Proxy)}: priamo"),
            };
        }

        if (input.ZpaAddress)
        {
            return (TargetRoute.ThroughTunnel, "DNS vrátil syntetickú IP 100.64.0.0/10 (Zscaler Private Access)");
        }

        if (input.CloudConnections == 0 && input.UdpSockets == 0)
        {
            return (TargetRoute.OutsideTunnel,
                "ZSATunnel beží, ale nemá žiadne spojenie mimo počítača, tunel teda neprenáša dáta");
        }

        string tunnel = $"ZSATunnel: {input.CloudConnections} vlastných TCP spojení von, {input.UdpSockets} UDP soketov";

        if (input.RedirectMode && input.Intercepted + input.NotIntercepted > 0)
        {
            return ClassifyRedirected(input);
        }

        if (input.RedirectMode)
        {
            return ClassifyRedirectedWithoutConnection(input);
        }

        if (input.ZscalerProxy)
        {
            return input.DirectOwners.Count == 0
                ? (TargetRoute.ThroughTunnel, $"{ProxyText(input.Proxy)} smeruje cieľ na Zscaler proxy")
                : (TargetRoute.Undetermined,
                    $"{ProxyText(input.Proxy)} smeruje cieľ na Zscaler proxy, ale {owners} sa pripája priamo na IP cieľa");
        }

        string proxyPart = input.Proxy.Kind switch
        {
            ProxyDecisionKind.Proxy => $"{ProxyText(input.Proxy)} smeruje cieľ na iný proxy než Zscaler",
            ProxyDecisionKind.Direct => $"{ProxyText(input.Proxy)}: priamo",
            ProxyDecisionKind.Unknown => $"{ProxyText(input.Proxy)} sa nepodarilo vyhodnotiť",
            _ => "systémový proxy nie je nastavený",
        };
        string ownersPart = input.DirectOwners.Count > 0 ? $"; priame spojenie: {owners}" : string.Empty;
        return (TargetRoute.Undetermined,
            $"tunel bez virtuálneho adaptéra (Z-Tunnel 2.0 ovládač) zachytáva prevádzku neviditeľne, trasu cieľa nemožno overiť; {proxyPart}; {tunnel}{ownersPart}");
    }

    /// <summary>
    /// Driver (WFP) mode: the driver redirects app connections to ZSATunnel's local port. Whether ZSATunnel then
    /// forwards a connection through the tunnel or lets it out as a bypass cannot be seen from the socket tables:
    /// verified on a real machine, ZSATunnel opens its own connection to the destination's IP in both cases (the
    /// tunnelled one is wrapped below the socket layer). What is certain is that Zscaler got the connection, so a
    /// target whose connections were all redirected is <see cref="TargetRoute.Intercepted"/>; mixed or
    /// not redirected connections stay undetermined.
    /// </summary>
    private static (TargetRoute Route, string Note) ClassifyRedirected(NoAdapterInput input)
    {
        const string unknownPath = "či ich posiela do firemného cloudu (tunel) alebo výnimkou (bypass) priamo, sa z PC zistiť nedá";
        int total = input.Intercepted + input.NotIntercepted;
        if (input.Intercepted == total)
        {
            return (TargetRoute.Intercepted,
                $"Zscaler ovládač odovzdal všetky spojenia ({total}) agentovi ZSATunnel, Zscaler ich teda vidí; {unknownPath}");
        }

        string seen = input.Intercepted == 0
            ? $"Zscaler ovládač nepresmeroval žiadne z {total} spojení na ZSATunnel (napr. spojenie vzniklo pred štartom Zscaleru alebo ide o výnimku ovládača)"
            : $"Zscaler ovládač presmeroval na ZSATunnel {input.Intercepted} z {total} spojení";
        return (TargetRoute.Undetermined, $"{seen}; {unknownPath}");
    }

    /// <summary>
    /// Driver (WFP) mode, target without a live connection. When the driver currently redirects every internet
    /// connection of every app, a new connection to the target would be intercepted as well; the note says this
    /// is an expectation, not an observation. Local network targets and partial redirection stay undetermined.
    /// </summary>
    private static (TargetRoute Route, string Note) ClassifyRedirectedWithoutConnection(NoAdapterInput input)
    {
        if (input.LocalTarget)
        {
            return (TargetRoute.Undetermined,
                "cieľ je v lokálnej sieti a nemá aktívne spojenie; či by ho Zscaler ovládač zachytil, sa nedá povedať");
        }

        if (input.InternetAppConnections > 0 && input.RedirectedAppConnections == input.InternetAppConnections)
        {
            return (TargetRoute.Intercepted,
                $"bez aktívneho spojenia, predpoklad: Zscaler ovládač teraz odovzdáva ZSATunnel všetky spojenia do internetu " +
                $"({input.InternetAppConnections} z {input.InternetAppConnections}), zachytil by teda aj spojenie na tento cieľ");
        }

        string coverage = input.InternetAppConnections > 0
            ? $"Zscaler ovládač (WFP) teraz odovzdáva ZSATunnel {input.RedirectedAppConnections} z {input.InternetAppConnections} spojení do internetu" +
              (input.NotRedirectedOwners is { Count: > 0 } owners ? $" (nie: {DescribeOwners(owners)})" : string.Empty)
            : "Zscaler ovládač (WFP) beží, ale teraz nevidno žiadne iné spojenie do internetu";
        return (TargetRoute.Undetermined,
            $"{coverage}; cieľ nemá aktívne spojenie, takže sa nedá povedať, či by ho zachytil");
    }

    /// <summary>
    /// Local network address: private IPv4 (10/8, 172.16/12, 192.168/16), link-local, loopback, IPv6 unique local
    /// or link-local. The ZPA range 100.64.0.0/10 is not local (it always goes through Zscaler).
    /// </summary>
    internal static bool IsLocalNetworkAddress(IPAddress address)
    {
        address = Canonicalize(address);
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            byte[] v6 = address.GetAddressBytes();
            return address.IsIPv6LinkLocal || (v6[0] & 0xFE) == 0xFC;
        }

        byte[] b = address.GetAddressBytes();
        return b[0] == 10 ||
               (b[0] == 172 && (b[1] & 0xF0) == 16) ||
               (b[0] == 192 && b[1] == 168) ||
               (b[0] == 169 && b[1] == 254);
    }

    private static string ProxyText(ProxyDecision proxy) => proxy.Source switch
    {
        "PAC" => "PAC skript",
        "WPAD" => "WPAD",
        "" => "systémový proxy",
        var other => other,
    };

    private static string DescribeOwners(IReadOnlyList<string> owners) => string.Join(", ",
        owners.GroupBy(o => o, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));

    /// <summary>
    /// True when the proxy chosen for the target is Zscaler: the local proxy port of ZSATunnel
    /// (e.g. 127.0.0.1:9000) or a host name containing "zscaler" (Zscaler cloud gateways).
    /// </summary>
    private static bool IsZscalerProxy(TunnelEvidence evidence, ProxyDecision decision, out ProxyDecision proxy)
    {
        proxy = decision;
        if (decision.Kind != ProxyDecisionKind.Proxy || decision.ProxyHost is not { } host)
        {
            return false;
        }

        if (host.Contains("zscaler", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        bool loopback = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                        (IPAddress.TryParse(host, out IPAddress? ip) && IPAddress.IsLoopback(ip));
        return loopback && evidence.LoopbackListenPorts.Contains(decision.ProxyPort);
    }

    /// <summary>100.64.0.0/10: carrier-grade NAT range that Zscaler Private Access hands out as synthetic IPs.</summary>
    internal static bool IsZpaSyntheticAddress(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        byte[] b = address.GetAddressBytes();
        return b[0] == 100 && (b[1] & 0xC0) == 64;
    }

    private static string ProcessName(int processId, Dictionary<int, string> cache)
    {
        if (processId <= 0)
        {
            return processId == 0 ? "System Idle" : "neznámy proces";
        }

        if (cache.TryGetValue(processId, out string? name))
        {
            return name;
        }

        try
        {
            using Process process = Process.GetProcessById(processId);
            name = process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            name = $"PID {processId}";
        }

        cache[processId] = name;
        return name;
    }

    /// <summary>What ZSATunnel's sockets reveal (TCP and UDP tables, no administrator rights needed).</summary>
    private sealed class TunnelEvidence
    {
        public HashSet<int> TunnelProcessIds { get; } = [];

        public bool TunnelRunning => TunnelProcessIds.Count > 0;

        /// <summary>Ports ZSATunnel listens on at loopback (its local proxy, e.g. 9000).</summary>
        public HashSet<int> LoopbackListenPorts { get; } = [];

        /// <summary>Ports ZSATunnel listens on, on any address (redirect targets of the driver).</summary>
        public HashSet<int> ListenPorts { get; } = [];

        /// <summary>Remote ends of redirected sockets: (original destination, app's local port).</summary>
        public HashSet<(IPAddress Remote, int Port)> Redirected { get; } = [];

        public bool RedirectMode => Redirected.Count > 0;

        public bool IsRedirected(TcpSocketRow app) => Redirected.Contains((app.Remote, app.LocalPort));

        public int CloudConnections { get; private set; }

        /// <summary>App connections (not ZSATunnel's) to internet addresses, see <see cref="MeasureCoverage"/>.</summary>
        public int InternetAppConnections { get; private set; }

        /// <summary>How many of <see cref="InternetAppConnections"/> the driver redirected to ZSATunnel.</summary>
        public int RedirectedAppConnections { get; private set; }

        /// <summary>Owners of the internet connections that were not redirected (one entry per connection).</summary>
        public List<int> NotRedirectedProcessIds { get; } = [];

        /// <summary>
        /// Zscaler's own processes (ZSATray, ZSAService, ZSAUpm, ...): the driver never redirects their connections
        /// to the cloud, so they say nothing about how other traffic is handled.
        /// </summary>
        private HashSet<int> ZscalerProcessIds { get; } = [];

        /// <summary>Counts how many app connections to the internet the driver redirects right now.</summary>
        public void MeasureCoverage(IEnumerable<TcpSocketRow> established)
        {
            if (!RedirectMode)
            {
                return;
            }

            ZscalerProcessIds.UnionWith(TunnelProcessIds);
            try
            {
                foreach (Process process in Process.GetProcesses())
                {
                    if (process.ProcessName.StartsWith("ZSA", StringComparison.OrdinalIgnoreCase))
                    {
                        ZscalerProcessIds.Add(process.Id);
                    }

                    process.Dispose();
                }
            }
            catch (InvalidOperationException)
            {
                // Process list not available; only ZSATunnel is left out.
            }

            foreach (TcpSocketRow socket in established)
            {
                if (ZscalerProcessIds.Contains(socket.ProcessId) || IsLocalNetworkAddress(socket.Remote) ||
                    SocketTableNative.IsUnspecified(socket.Remote))
                {
                    continue;
                }

                InternetAppConnections++;
                if (IsRedirected(socket))
                {
                    RedirectedAppConnections++;
                }
                else
                {
                    NotRedirectedProcessIds.Add(socket.ProcessId);
                }
            }
        }

        public int UdpSockets { get; private set; }

        public static TunnelEvidence Capture(List<TcpSocketRow> sockets)
        {
            var evidence = new TunnelEvidence();
            try
            {
                foreach (Process process in Process.GetProcessesByName(TunnelProcess))
                {
                    evidence.TunnelProcessIds.Add(process.Id);
                    process.Dispose();
                }
            }
            catch (InvalidOperationException)
            {
                // Process list not available; treat the tunnel as not running.
            }

            if (!evidence.TunnelRunning)
            {
                return evidence;
            }

            List<TcpSocketRow> own = sockets.Where(s => evidence.TunnelProcessIds.Contains(s.ProcessId)).ToList();
            foreach (TcpSocketRow socket in own.Where(s => s.State == SocketTableNative.TcpStateListen))
            {
                evidence.ListenPorts.Add(socket.LocalPort);
                if (IPAddress.IsLoopback(socket.Local) || SocketTableNative.IsUnspecified(socket.Local))
                {
                    evidence.LoopbackListenPorts.Add(socket.LocalPort);
                }
            }

            foreach (TcpSocketRow socket in own.Where(s => s.State == SocketTableNative.TcpStateEstablished &&
                                                           !IPAddress.IsLoopback(s.Remote)))
            {
                if (evidence.ListenPorts.Contains(socket.LocalPort))
                {
                    // Accepted on the proxy port from a non-loopback "remote": a connection redirected by the driver.
                    evidence.Redirected.Add((socket.Remote, socket.RemotePort));
                }
                else
                {
                    evidence.CloudConnections++;
                }
            }

            evidence.UdpSockets = (SocketTableNative.GetUdpTable() ?? [])
                .Count(u => evidence.TunnelProcessIds.Contains(u.ProcessId) &&
                            !IPAddress.IsLoopback(Canonicalize(u.Local)));
            return evidence;
        }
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

    /// <summary>
    /// All TCP sockets with their owning process. Falls back to the managed API (no process ids,
    /// only established connections) when the native table cannot be read.
    /// </summary>
    private static List<TcpSocketRow> GetTcpSockets()
    {
        if (SocketTableNative.GetTcpTable() is { } rows)
        {
            return rows
                .Select(r => r with { Local = Canonicalize(r.Local), Remote = Canonicalize(r.Remote) })
                .ToList();
        }

        var result = new List<TcpSocketRow>();
        try
        {
            foreach (TcpConnectionInformation connection in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
            {
                if (connection.State == TcpState.Established)
                {
                    result.Add(new TcpSocketRow(
                        Canonicalize(connection.LocalEndPoint.Address),
                        connection.LocalEndPoint.Port,
                        Canonicalize(connection.RemoteEndPoint.Address),
                        connection.RemoteEndPoint.Port,
                        SocketTableNative.TcpStateEstablished,
                        -1));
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
