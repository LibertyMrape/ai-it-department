namespace AiItDepartment.Core.Security;

public sealed record TlsInfo(
    string Host,
    bool Connected,
    string? Protocol,
    string? Subject,
    string? Issuer,
    DateTimeOffset? NotBefore,
    DateTimeOffset? NotAfter,
    bool ChainValid,
    bool NameMatches,
    string? Error = null);

public sealed record HttpProbeResult(
    string Url,
    bool Success,
    int StatusCode,
    IReadOnlyDictionary<string, string> Headers,
    bool? HttpRedirectsToHttps,
    string? Error = null);

public sealed record PortResult(int Port, string Service, bool Open, bool Risky);

public sealed record HeaderGrade(string Header, bool Present, string? Value, int Points, int MaxPoints, string Advice);

public sealed record ScoredFindings(int Score, int MaxScore, IReadOnlyList<Reporting.Finding> Findings)
{
    public double Percent => MaxScore == 0 ? 100 : Math.Round(100.0 * Score / MaxScore, 0);
}

public sealed class SecurityScanOptions
{
    public bool ScanPorts { get; set; }
    /// <summary>Port scanning only runs when the user confirms they own / are authorised to test the host.</summary>
    public bool OwnershipConfirmed { get; set; }
    public int PortTimeoutMs { get; set; } = 1200;
    public IReadOnlyList<int>? Ports { get; set; }
}
