namespace AiItDepartment.Core.Network;

public sealed record PingStats(string Host, int Sent, int Received, double? AvgMs, double? MinMs, double? MaxMs, double? JitterMs, string? Error = null)
{
    public double LossPercent => Sent == 0 ? 100 : Math.Round(100.0 * (Sent - Received) / Sent, 1);
    public bool Reachable => Received > 0;
}

public sealed record DnsTiming(string Host, bool Success, double ElapsedMs, IReadOnlyList<string> Addresses, string? Error = null);

public sealed record ThroughputResult(string Url, bool Success, long Bytes, double Seconds, string? Error = null)
{
    public double Mbps => Success && Seconds > 0 ? Math.Round(Bytes * 8 / Seconds / 1_000_000, 2) : 0;
}

public sealed record InterfaceInfo(
    string Name,
    string Description,
    string Type,
    bool IsUp,
    long SpeedMbps,
    IReadOnlyList<string> Addresses,
    IReadOnlyList<string> Gateways,
    IReadOnlyList<string> DnsServers)
{
    public bool IsWireless => Type.Contains("Wireless", StringComparison.OrdinalIgnoreCase);
}

public sealed record NetworkMeasurements(
    IReadOnlyList<PingStats> Pings,
    PingStats? Gateway,
    IReadOnlyList<DnsTiming> Dns,
    ThroughputResult? Throughput,
    IReadOnlyList<InterfaceInfo> Interfaces)
{
    /// <summary>The interface that carries the default route (has a gateway and is up).</summary>
    public InterfaceInfo? Primary => Interfaces.FirstOrDefault(i => i.IsUp && i.Gateways.Count > 0);
}

/// <summary>Configurable targets for diagnostics (bound from appsettings "Diagnostics" or CLI flags).</summary>
public sealed class DiagnosticsOptions
{
    public static readonly IReadOnlyList<string> DefaultPingHosts = ["1.1.1.1", "8.8.8.8", "www.google.com"];
    public static readonly IReadOnlyList<string> DefaultDnsHosts = ["www.google.com", "www.microsoft.com", "www.wikipedia.org"];

    // Empty by default so configuration binding replaces (rather than appends to) the host lists; see WithDefaults().
    public List<string> PingHosts { get; set; } = [];
    public List<string> DnsHosts { get; set; } = [];
    public string ThroughputUrl { get; set; } = "https://speed.cloudflare.com/__down?bytes=10000000";
    public int PingCount { get; set; } = 5;
    public int PingTimeoutMs { get; set; } = 1500;
    public int ThroughputTimeoutSeconds { get; set; } = 20;
    public bool RunThroughput { get; set; } = true;
    /// <summary>Optional: the speed the business pays for, used to judge throughput.</summary>
    public double? ExpectedDownMbps { get; set; }

    /// <summary>Fills empty host lists with sensible public defaults.</summary>
    public DiagnosticsOptions WithDefaults()
    {
        if (PingHosts.Count == 0) PingHosts = [.. DefaultPingHosts];
        if (DnsHosts.Count == 0) DnsHosts = [.. DefaultDnsHosts];
        PingCount = Math.Clamp(PingCount, 1, 20);
        return this;
    }
}
