namespace AiItDepartment.Core.Network;

/// <summary>Abstraction over real network I/O so diagnostics logic is unit-testable and CI is deterministic.</summary>
public interface INetworkProbe
{
    Task<PingStats> PingAsync(string host, int count, int timeoutMs, CancellationToken ct = default);
    Task<DnsTiming> ResolveAsync(string host, CancellationToken ct = default);
    Task<ThroughputResult> DownloadAsync(string url, TimeSpan timeout, CancellationToken ct = default);
    IReadOnlyList<InterfaceInfo> GetInterfaces();
}
