using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ZSWatchDog.Services;

/// <summary>How the current user's system proxy settings treat a URL.</summary>
internal enum ProxyDecisionKind
{
    /// <summary>No proxy, PAC script or auto-detection is configured.</summary>
    NotConfigured,

    /// <summary>The configuration sends the URL directly (PAC "DIRECT" or the proxy bypass list).</summary>
    Direct,

    /// <summary>The URL goes to a proxy.</summary>
    Proxy,

    /// <summary>A PAC script or auto-detection is configured but could not be evaluated.</summary>
    Unknown,
}

/// <summary>Result of evaluating the system proxy settings for one target.</summary>
/// <param name="Kind">Direct, proxy, ...</param>
/// <param name="Source">"PAC", "WPAD" or "proxy" (static proxy with bypass list).</param>
/// <param name="ProxyHost">Host of the first proxy, for <see cref="ProxyDecisionKind.Proxy"/>.</param>
/// <param name="ProxyPort">Port of the first proxy, or 0 when the proxy string has none.</param>
internal sealed record ProxyDecision(ProxyDecisionKind Kind, string Source, string? ProxyHost = null, int ProxyPort = 0)
{
    public static ProxyDecision NotConfigured { get; } = new(ProxyDecisionKind.NotConfigured, string.Empty);
}

/// <summary>
/// Evaluates the current user's proxy settings (the ones browsers use: static proxy, bypass list,
/// PAC script via AutoConfigURL, WPAD auto-detection) for a target with WinHTTP, the same engine Windows uses.
/// Evaluating a PAC script makes WinHTTP download it (as the browsers already do); nothing is sent to the target.
/// Results are cached, so a short check interval does not evaluate the PAC script on every tick.
/// Thread-safe; meant to be called from the worker thread of the periodic check.
/// </summary>
internal sealed class SystemProxyResolver : IDisposable
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ConfigCacheDuration = TimeSpan.FromSeconds(30);
    private const int TimeoutMilliseconds = 5000;

    private const int AccessTypeNoProxy = 1;
    private const int AccessTypeNamedProxy = 3;
    private const int AutoProxyAutoDetect = 0x1;
    private const int AutoProxyConfigUrl = 0x2;
    private const int AutoDetectTypeDhcp = 0x1;
    private const int AutoDetectTypeDnsA = 0x2;

    private readonly ConcurrentDictionary<string, (DateTime AtUtc, ProxyDecision Decision)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly object _sessionLock = new();
    private IntPtr _session;
    private (DateTime AtUtc, IeProxyConfig Config)? _config;
    private bool _disposed;

    /// <summary>Returns how the system proxy settings route <c>https://{host}/</c>.</summary>
    public ProxyDecision Evaluate(string host)
    {
        DateTime now = DateTime.UtcNow;
        IeProxyConfig config = GetConfig(now);
        string cacheKey = $"{config.GetHashCode()}|{host}";
        if (_cache.TryGetValue(cacheKey, out var cached) && now - cached.AtUtc < CacheDuration)
        {
            return cached.Decision;
        }

        ProxyDecision decision = EvaluateUncached(host, config);
        _cache[cacheKey] = (now, decision);
        return decision;
    }

    public void Dispose()
    {
        lock (_sessionLock)
        {
            _disposed = true;
            if (_session != IntPtr.Zero)
            {
                WinHttpCloseHandle(_session);
                _session = IntPtr.Zero;
            }
        }
    }

    private ProxyDecision EvaluateUncached(string host, IeProxyConfig config)
    {
        if (config.AutoConfigUrl is not null || config.AutoDetect)
        {
            string source = config.AutoConfigUrl is not null ? "PAC" : "WPAD";
            string? proxyList = EvaluatePac(host, config);
            if (proxyList is null)
            {
                // WinHTTP falls back to the static proxy when the PAC script fails; so do we, but say so.
                return config.Proxy is not null
                    ? EvaluateStatic(host, config) with { Source = $"{source} nedostupný, proxy" }
                    : new ProxyDecision(ProxyDecisionKind.Unknown, source);
            }

            return FromProxyList(proxyList, source, preferHttps: false);
        }

        return config.Proxy is not null ? EvaluateStatic(host, config) : ProxyDecision.NotConfigured;
    }

    private static ProxyDecision EvaluateStatic(string host, IeProxyConfig config)
    {
        if (IsBypassed(host, config.ProxyBypass))
        {
            return new ProxyDecision(ProxyDecisionKind.Direct, "proxy");
        }

        return FromProxyList(config.Proxy!, "proxy", preferHttps: true);
    }

    /// <summary>
    /// Parses a WinHTTP / IE proxy string: "host:port", "host:port;host2:port", "DIRECT",
    /// or per-scheme "http=host:port;https=host:port".
    /// </summary>
    internal static ProxyDecision FromProxyList(string proxyList, string source, bool preferHttps)
    {
        List<string> entries = proxyList
            .Split([';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        if (preferHttps && entries.Any(e => e.Contains('=')))
        {
            string? https = entries.FirstOrDefault(e => e.StartsWith("https=", StringComparison.OrdinalIgnoreCase));
            entries = https is null ? [] : [https["https=".Length..]];
        }

        // PAC results may still carry the PAC keywords.
        string? first = entries
            .Where(e => !e.Equals("PROXY", StringComparison.OrdinalIgnoreCase) &&
                        !e.Equals("HTTPS", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        if (first is null || first.Equals("DIRECT", StringComparison.OrdinalIgnoreCase))
        {
            return new ProxyDecision(ProxyDecisionKind.Direct, source);
        }

        first = Regex.Replace(first, "^[a-z]+://", string.Empty, RegexOptions.IgnoreCase).TrimEnd('/');
        (string proxyHost, int port) = SplitHostPort(first);
        return new ProxyDecision(ProxyDecisionKind.Proxy, source, proxyHost, port);
    }

    internal static (string Host, int Port) SplitHostPort(string value)
    {
        if (value.StartsWith('['))
        {
            int end = value.IndexOf(']');
            if (end > 0)
            {
                string host6 = value[1..end];
                return end + 2 <= value.Length && value[end + 1] == ':' && int.TryParse(value[(end + 2)..], out int p6)
                    ? (host6, p6)
                    : (host6, 0);
            }
        }

        int colon = value.LastIndexOf(':');
        if (colon > 0 && colon == value.IndexOf(':') && int.TryParse(value[(colon + 1)..], out int port))
        {
            return (value[..colon].ToLowerInvariant(), port);
        }

        return (value.ToLowerInvariant(), 0);
    }

    /// <summary>Matches the IE bypass list syntax: "&lt;local&gt;;*.example.com;10.*".</summary>
    internal static bool IsBypassed(string host, string? bypassList)
    {
        if (string.IsNullOrWhiteSpace(bypassList))
        {
            return false;
        }

        foreach (string raw in bypassList.Split([';', ' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string pattern = raw.Trim();
            if (pattern.Equals("<local>", StringComparison.OrdinalIgnoreCase))
            {
                if (!host.Contains('.') && !IPAddress.TryParse(host, out _))
                {
                    return true;
                }

                continue;
            }

            pattern = Regex.Replace(pattern, "^[a-z]+://", string.Empty, RegexOptions.IgnoreCase);
            string regex = "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
            if (Regex.IsMatch(host, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return true;
            }
        }

        return false;
    }

    private IeProxyConfig GetConfig(DateTime now)
    {
        if (_config is { } cached && now - cached.AtUtc < ConfigCacheDuration)
        {
            return cached.Config;
        }

        IeProxyConfig config = ReadIeConfig();
        _config = (now, config);
        return config;
    }

    private static IeProxyConfig ReadIeConfig()
    {
        var native = default(WinHttpCurrentUserIeProxyConfig);
        try
        {
            if (!WinHttpGetIEProxyConfigForCurrentUser(ref native))
            {
                return IeProxyConfig.None;
            }

            return new IeProxyConfig(
                native.AutoDetect,
                Normalize(Marshal.PtrToStringUni(native.AutoConfigUrl)),
                Normalize(Marshal.PtrToStringUni(native.Proxy)),
                Normalize(Marshal.PtrToStringUni(native.ProxyBypass)));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return IeProxyConfig.None;
        }
        finally
        {
            FreeGlobal(native.AutoConfigUrl);
            FreeGlobal(native.Proxy);
            FreeGlobal(native.ProxyBypass);
        }

        static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>Runs the PAC script (or WPAD) for the target; returns the proxy list or <c>null</c> on failure.</summary>
    private string? EvaluatePac(string host, IeProxyConfig config)
    {
        lock (_sessionLock)
        {
            if (_disposed)
            {
                return null;
            }

            try
            {
                if (_session == IntPtr.Zero)
                {
                    _session = WinHttpOpen("ZSWatchDog", AccessTypeNoProxy, null, null, 0);
                    if (_session == IntPtr.Zero)
                    {
                        return null;
                    }

                    WinHttpSetTimeouts(_session, TimeoutMilliseconds, TimeoutMilliseconds, TimeoutMilliseconds, TimeoutMilliseconds);
                }

                var options = new WinHttpAutoProxyOptions
                {
                    Flags = config.AutoConfigUrl is not null ? AutoProxyConfigUrl : AutoProxyAutoDetect,
                    AutoDetectFlags = config.AutoConfigUrl is not null ? 0 : AutoDetectTypeDhcp | AutoDetectTypeDnsA,
                    AutoConfigUrl = config.AutoConfigUrl,
                    AutoLogonIfChallenged = true,
                };

                string url = $"https://{(host.Contains(':') ? $"[{host}]" : host)}/";
                if (!WinHttpGetProxyForUrl(_session, url, ref options, out WinHttpProxyInfo info))
                {
                    Debug.WriteLine($"ZSWatchDog: PAC evaluation for '{host}' failed: {Marshal.GetLastWin32Error()}");
                    return null;
                }

                try
                {
                    return info.AccessType == AccessTypeNamedProxy
                        ? Marshal.PtrToStringUni(info.Proxy) ?? "DIRECT"
                        : "DIRECT";
                }
                finally
                {
                    FreeGlobal(info.Proxy);
                    FreeGlobal(info.ProxyBypass);
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                return null;
            }
        }
    }

    private static void FreeGlobal(IntPtr pointer)
    {
        if (pointer != IntPtr.Zero)
        {
            GlobalFree(pointer);
        }
    }

    private sealed record IeProxyConfig(bool AutoDetect, string? AutoConfigUrl, string? Proxy, string? ProxyBypass)
    {
        public static IeProxyConfig None { get; } = new(false, null, null, null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinHttpCurrentUserIeProxyConfig
    {
        [MarshalAs(UnmanagedType.Bool)] public bool AutoDetect;
        public IntPtr AutoConfigUrl;
        public IntPtr Proxy;
        public IntPtr ProxyBypass;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinHttpAutoProxyOptions
    {
        public int Flags;
        public int AutoDetectFlags;
        [MarshalAs(UnmanagedType.LPWStr)] public string? AutoConfigUrl;
        public IntPtr Reserved1;
        public int Reserved2;
        [MarshalAs(UnmanagedType.Bool)] public bool AutoLogonIfChallenged;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinHttpProxyInfo
    {
        public int AccessType;
        public IntPtr Proxy;
        public IntPtr ProxyBypass;
    }

    [DllImport("winhttp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpGetIEProxyConfigForCurrentUser(ref WinHttpCurrentUserIeProxyConfig config);

    [DllImport("winhttp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr WinHttpOpen(string agent, int accessType, string? proxyName, string? proxyBypass, int flags);

    [DllImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpSetTimeouts(IntPtr handle, int resolve, int connect, int send, int receive);

    [DllImport("winhttp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpGetProxyForUrl(
        IntPtr session, string url, ref WinHttpAutoProxyOptions options, out WinHttpProxyInfo proxyInfo);

    [DllImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpCloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr memory);
}
