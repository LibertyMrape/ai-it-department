using System.Text.Json.Nodes;
using AiItDepartment.Core.Agent;
using AiItDepartment.Core.Network;
using AiItDepartment.Core.Security;
using AiItDepartment.Core.Sizing;

namespace AiItDepartment.Tests;

/// <summary>Deterministic network probe: no sockets, no ICMP — CI-safe.</summary>
internal sealed class FakeNetworkProbe : INetworkProbe
{
    public Dictionary<string, PingStats> Pings { get; } = new(StringComparer.OrdinalIgnoreCase);
    public double DnsMs { get; set; } = 20;
    public bool DnsFails { get; set; }
    public ThroughputResult Throughput { get; set; } = new("https://test/file", true, 12_500_000, 1.0); // 100 Mbps
    public List<InterfaceInfo> Interfaces { get; } =
    [
        new("Ethernet", "Intel Ethernet", "Ethernet", true, 1000, ["192.168.1.10"], ["192.168.1.1"], ["192.168.1.1"]),
    ];

    public PingStats DefaultPing { get; set; } = NetworkMath.Summarise("x", 5, [20, 22, 21, 20, 22]);

    public FakeNetworkProbe()
    {
        Pings["192.168.1.1"] = NetworkMath.Summarise("192.168.1.1", 5, [1, 1, 2, 1, 1]);
    }

    public Task<PingStats> PingAsync(string host, int count, int timeoutMs, CancellationToken ct = default) =>
        Task.FromResult(Pings.TryGetValue(host, out var p) ? p : DefaultPing with { Host = host });

    public Task<DnsTiming> ResolveAsync(string host, CancellationToken ct = default) =>
        Task.FromResult(DnsFails ? new DnsTiming(host, false, 3000, [], "timeout") : new DnsTiming(host, true, DnsMs, ["203.0.113.10"]));

    public Task<ThroughputResult> DownloadAsync(string url, TimeSpan timeout, CancellationToken ct = default) => Task.FromResult(Throughput);

    public IReadOnlyList<InterfaceInfo> GetInterfaces() => Interfaces;

    public static FakeNetworkProbe Wifi()
    {
        var p = new FakeNetworkProbe();
        p.Interfaces.Clear();
        p.Interfaces.Add(new("Wi-Fi", "Wireless adapter", "Wireless80211", true, 300, ["192.168.1.20"], ["192.168.1.1"], ["192.168.1.1"]));
        return p;
    }
}

internal sealed class FakeSecurityProbe : ISecurityProbe
{
    public TlsInfo? Tls { get; set; }
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool? Redirects { get; set; } = true;
    public Dictionary<string, List<string>> Txt { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<int> OpenPorts { get; } = [];
    public List<int> PortsProbed { get; } = [];

    public Task<TlsInfo> GetTlsInfoAsync(string host, int port = 443, CancellationToken ct = default) =>
        Task.FromResult(Tls ?? new TlsInfo(host, true, "TLS 1.3", $"CN={host}", "CN=R11, O=Let's Encrypt, C=US",
            new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero), true, true));

    public Task<HttpProbeResult> GetHttpAsync(string host, CancellationToken ct = default) =>
        Task.FromResult(new HttpProbeResult($"https://{host}/", true, 200, Headers, Redirects));

    public Task<IReadOnlyList<string>> GetTxtRecordsAsync(string name, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(Txt.TryGetValue(name, out var v) ? v : []);

    public Task<bool> IsPortOpenAsync(string host, int port, int timeoutMs, CancellationToken ct = default)
    {
        lock (PortsProbed) PortsProbed.Add(port);
        return Task.FromResult(OpenPorts.Contains(port));
    }

    public static FakeSecurityProbe WellConfigured(string domain = "example.com")
    {
        var p = new FakeSecurityProbe();
        p.Headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
        p.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'";
        p.Headers["X-Frame-Options"] = "DENY";
        p.Headers["X-Content-Type-Options"] = "nosniff";
        p.Headers["Referrer-Policy"] = "no-referrer";
        p.Headers["Permissions-Policy"] = "camera=()";
        p.Txt[domain] = ["v=spf1 include:_spf.example.net -all", "google-site-verification=abc"];
        p.Txt["_dmarc." + domain] = ["v=DMARC1; p=reject; rua=mailto:d@" + domain];
        return p;
    }
}

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>Scripted LLM: returns queued assistant messages and records what it was sent.</summary>
internal sealed class ScriptedLlm(params JsonObject[] replies) : ILlmClient
{
    private readonly Queue<JsonObject> _replies = new(replies);
    public List<JsonArray> Requests { get; } = [];
    public string Model => "scripted-test-model";

    public Task<JsonObject> CompleteAsync(JsonArray messages, JsonArray tools, CancellationToken ct = default)
    {
        Requests.Add((JsonArray)messages.DeepClone());
        return _replies.Count == 0
            ? throw new HttpRequestException("no more scripted replies")
            : Task.FromResult(_replies.Dequeue());
    }

    public static JsonObject ToolCall(string name, string argsJson, string id = "call_1") => new()
    {
        ["role"] = "assistant",
        ["content"] = null,
        ["tool_calls"] = new JsonArray(new JsonObject
        {
            ["id"] = id,
            ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = name, ["arguments"] = argsJson },
        }),
    };

    public static JsonObject Text(string content) => new() { ["role"] = "assistant", ["content"] = content };
}

internal static class TestData
{
    public const string CatalogueJson = """
    {
      "currency": "USD",
      "connectivity": [
        { "id": "lte-20",  "name": "LTE 20",     "technology": "LTE",   "downMbps": 20,  "upMbps": 5,   "monthlyPrice": 20, "dataCapGb": 100, "typicalLatencyMs": 45 },
        { "id": "fib-30",  "name": "Fibre 30",   "technology": "Fibre", "downMbps": 30,  "upMbps": 30,  "monthlyPrice": 40, "typicalLatencyMs": 6 },
        { "id": "lte-100", "name": "LTE 100",    "technology": "LTE",   "downMbps": 100, "upMbps": 20,  "monthlyPrice": 45, "dataCapGb": 400, "typicalLatencyMs": 40 },
        { "id": "fib-100", "name": "Fibre 100",  "technology": "Fibre", "downMbps": 100, "upMbps": 100, "monthlyPrice": 80, "typicalLatencyMs": 5 }
      ],
      "cloudBundles": [
        { "id": "s", "name": "Small", "maxUsers": 10, "pricePerUser": 4, "basePrice": 0,  "storageGbPerUser": 30,  "backupGb": 100 },
        { "id": "m", "name": "Medium", "maxUsers": 50, "pricePerUser": 8, "basePrice": 10, "storageGbPerUser": 100, "backupGb": 1000 }
      ]
    }
    """;

    public static PlanCatalogue Catalogue() => PlanCatalogue.FromJson(CatalogueJson);

    public static ItAgent Agent(INetworkProbe? net = null, ISecurityProbe? sec = null, ILlmClient? llm = null) =>
        AgentFactory.Create(new DiagnosticsOptions { RunThroughput = true }, Catalogue(), net ?? new FakeNetworkProbe(), sec ?? FakeSecurityProbe.WellConfigured(), llm);
}
