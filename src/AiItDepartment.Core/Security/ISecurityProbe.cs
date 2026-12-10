namespace AiItDepartment.Core.Security;

/// <summary>Network I/O used by the security check (mocked in tests).</summary>
public interface ISecurityProbe
{
    Task<TlsInfo> GetTlsInfoAsync(string host, int port = 443, CancellationToken ct = default);
    Task<HttpProbeResult> GetHttpAsync(string host, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetTxtRecordsAsync(string name, CancellationToken ct = default);
    Task<bool> IsPortOpenAsync(string host, int port, int timeoutMs, CancellationToken ct = default);
}
