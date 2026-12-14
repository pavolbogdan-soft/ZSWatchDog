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
/// Detects whether Zscaler is active, which watched targets currently have open TCP connections,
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
    /// Returns the watched targets (as written in the configuration) that currently have
    /// an established TCP connection from this machine.
    /// </summary>
    public IReadOnlyList<string> FindActiveWatchedTargets(IEnumerable<string> watchedTargets)
    {
        ArgumentNullException.ThrowIfNull(watchedTargets);

        HashSet<IPAddress> remoteAddresses = GetEstablishedRemoteAddresses();
        if (remoteAddresses.Count == 0)
        {
            return [];
        }

        var hits = new List<string>();
        foreach (string rawTarget in watchedTargets)
        {
            string host = NormalizeTarget(rawTarget);
            if (host.Length == 0)
            {
                continue;
            }

            IPAddress[] targetAddresses = ResolveTarget(host);
            if (targetAddresses.Any(a => remoteAddresses.Contains(Canonicalize(a))))
            {
                hits.Add(host);
            }
        }

        return hits;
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

    private static HashSet<IPAddress> GetEstablishedRemoteAddresses()
    {
        var result = new HashSet<IPAddress>();
        try
        {
            foreach (TcpConnectionInformation connection in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
            {
                if (connection.State == TcpState.Established)
                {
                    result.Add(Canonicalize(connection.RemoteEndPoint.Address));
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

    private static string? FindActiveZscalerAdapter()
    {
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus == OperationalStatus.Up
                    && (nic.Name.Contains("Zscaler", StringComparison.OrdinalIgnoreCase)
                        || nic.Description.Contains("Zscaler", StringComparison.OrdinalIgnoreCase)))
                {
                    return nic.Name;
                }
            }
        }
        catch (NetworkInformationException ex)
        {
            Debug.WriteLine($"ZSWatchDog: failed to enumerate network adapters: {ex}");
        }

        return null;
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
