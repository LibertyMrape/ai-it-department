using AiItDepartment.Core.Network;
using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Tests;

public class NetworkAnalyzerTests
{
    private static readonly InterfaceInfo Ethernet = new("Ethernet", "NIC", "Ethernet", true, 1000, ["192.168.1.10"], ["192.168.1.1"], ["192.168.1.1"]);
    private static readonly InterfaceInfo Wifi = new("Wi-Fi", "WLAN", "Wireless80211", true, 300, ["192.168.1.20"], ["192.168.1.1"], ["192.168.1.1"]);

    private static PingStats Ping(string host, params double[] times) => NetworkMath.Summarise(host, 5, times);

    private static NetworkMeasurements M(
        IEnumerable<PingStats>? pings = null, PingStats? gateway = null, double dnsMs = 20, bool dnsFail = false,
        ThroughputResult? tp = null, InterfaceInfo? nic = null) =>
        new(
            [.. pings ?? [Ping("1.1.1.1", 20, 21, 20, 22, 21), Ping("8.8.8.8", 25, 24, 26, 25, 25)]],
            gateway ?? Ping("192.168.1.1", 1, 1, 2, 1, 1),
            [new DnsTiming("a.com", !dnsFail, dnsFail ? 5000 : dnsMs, dnsFail ? [] : ["203.0.113.1"])],
            tp ?? new ThroughputResult("u", true, 12_500_000, 1),
            nic is null ? [Ethernet] : [nic]);

    [Fact]
    public void HealthyConnection_HasNoWarnings()
    {
        var f = NetworkAnalyzer.Analyze(M());

        Assert.DoesNotContain(f, x => x.Severity >= Severity.Warning);
        Assert.Equal("Healthy", NetworkAnalyzer.Verdict(f));
        Assert.Contains(f, x => x.Title == "Link to your router is healthy");
    }

    [Fact]
    public void HighLatency_IsCritical()
    {
        var f = NetworkAnalyzer.Analyze(M(pings: [Ping("1.1.1.1", 210, 220, 205, 215, 210)]));

        Assert.Contains(f, x => x.Title == "High latency" && x.Severity == Severity.Critical);
        Assert.Equal("Poor", NetworkAnalyzer.Verdict(f));
    }

    [Fact]
    public void PacketLoss_WithHealthyRouter_PointsAtIsp()
    {
        var f = NetworkAnalyzer.Analyze(M(pings: [Ping("1.1.1.1", 30, 31, 30)]), null); // 3 of 5 replies = 40% loss
        var loss = f.Single(x => x.Title == "Packet loss");

        Assert.Equal(Severity.Critical, loss.Severity);
        Assert.Contains("internet provider", loss.FixSteps[0], StringComparison.Ordinal);
    }

    [Fact]
    public void SlowRouterOnWifi_BlamesLocalNetworkWithWifiSteps()
    {
        var f = NetworkAnalyzer.Analyze(M(gateway: Ping("192.168.1.1", 45, 60, 80, 50, 70), nic: Wifi));
        var lan = f.Single(x => x.Title == "Slow or unstable link to your router");

        Assert.Contains(lan.FixSteps, s => s.Contains("5 GHz", StringComparison.Ordinal));
        Assert.Contains("inside your office", lan.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(300, Severity.Warning)]
    [InlineData(800, Severity.Critical)]
    public void SlowDns_RecommendsPublicResolver(double ms, Severity severity)
    {
        var dns = NetworkAnalyzer.Analyze(M(dnsMs: ms)).Single(x => x.Title == "Slow DNS lookups");

        Assert.Equal(severity, dns.Severity);
        Assert.Contains("1.1.1.1", dns.FixSteps[0], StringComparison.Ordinal);
    }

    [Fact]
    public void DnsFailure_IsCritical() =>
        Assert.Contains(NetworkAnalyzer.Analyze(M(dnsFail: true)), x => x.Title == "DNS is not working" && x.Severity == Severity.Critical);

    [Fact]
    public void ThroughputBelowHalfOfPlan_IsFlagged()
    {
        var f = NetworkAnalyzer.Analyze(M(tp: new ThroughputResult("u", true, 1_250_000, 1)), expectedDownMbps: 50); // 10 Mbps

        Assert.Contains(f, x => x.Title == "Slower than the plan you pay for");
    }

    [Fact]
    public void BlockedPing_WithWorkingDownload_IsNotAnOutage()
    {
        // Cloud servers often drop ping, but the speed test proves the internet works.
        var noReplies = new[] { NetworkMath.Summarise("1.1.1.1", 5, []), NetworkMath.Summarise("8.8.8.8", 5, []) };
        var f = NetworkAnalyzer.Analyze(M(pings: noReplies, gateway: NetworkMath.Summarise("169.254.1.1", 5, [])));

        Assert.DoesNotContain(f, x => x.Title == "Internet unreachable");
        Assert.Contains(f, x => x.Title == "Ping is blocked on this network");
        Assert.Contains(f, x => x.Title == "Router does not answer pings" && x.Severity == Severity.Info);
        Assert.Equal("Healthy", NetworkAnalyzer.Verdict(f));
    }

    [Fact]
    public void NoReplies_AndFailedDownload_IsCritical()
    {
        var noReplies = new[] { NetworkMath.Summarise("1.1.1.1", 5, []) };
        var f = NetworkAnalyzer.Analyze(M(pings: noReplies, tp: new ThroughputResult("u", false, 0, 0, "timed out")));

        Assert.Contains(f, x => x.Title == "Internet unreachable" && x.Severity == Severity.Critical);
    }

    [Fact]
    public void NoGateway_AndNoReplies_AreCritical()
    {
        var down = new InterfaceInfo("Ethernet", "NIC", "Ethernet", false, 0, [], [], []);
        var m = new NetworkMeasurements([NetworkMath.Summarise("1.1.1.1", 5, [])], null, [], null, [down]);
        var f = NetworkAnalyzer.Analyze(m);

        Assert.Contains(f, x => x.Title == "No active network connection");
        Assert.Contains(f, x => x.Title == "Internet unreachable");
    }

    [Fact]
    public void NetworkMath_ComputesLossAndJitter()
    {
        var p = NetworkMath.Summarise("h", 5, [10, 20, 10, 20]);

        Assert.Equal(20, p.LossPercent);
        Assert.Equal(15, p.AvgMs);
        Assert.Equal(10, p.JitterMs);
        Assert.Equal(100, NetworkMath.Summarise("h", 4, []).LossPercent);
    }

    [Fact]
    public void Throughput_MbpsCalculation() =>
        Assert.Equal(80, new ThroughputResult("u", true, 20_000_000, 2).Mbps); // 160 Mbit / 2 s
}

public class NetworkDiagnosticsServiceTests
{
    [Fact]
    public async Task RunAsync_PingsGatewayAndConfiguredHosts_ThenBuildsReport()
    {
        var probe = new FakeNetworkProbe();
        var svc = new NetworkDiagnosticsService(probe, new DiagnosticsOptions { PingHosts = ["a.test", "b.test"], DnsHosts = ["c.test"] });

        var d = await svc.RunAsync();

        Assert.Equal(2, d.Measurements.Pings.Count);
        Assert.Equal("192.168.1.1", d.Measurements.Gateway!.Host);
        Assert.Equal(100, d.Measurements.Throughput!.Mbps);
        Assert.Equal("Healthy", d.Verdict);

        var md = ReportRenderer.ToMarkdown(NetworkDiagnosticsService.BuildReport(d));
        Assert.Contains("192.168.1.1 (router)", md, StringComparison.Ordinal);
        Assert.Contains("## DNS resolution", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Options_WithDefaults_FillsEmptyHostLists()
    {
        var o = new DiagnosticsOptions().WithDefaults();

        Assert.Equal(DiagnosticsOptions.DefaultPingHosts, o.PingHosts);
        Assert.NotEmpty(o.DnsHosts);
    }

    [Fact]
    public async Task SkipsThroughput_WhenDisabled()
    {
        var d = await new NetworkDiagnosticsService(new FakeNetworkProbe(), new DiagnosticsOptions { RunThroughput = false }).RunAsync();

        Assert.Null(d.Measurements.Throughput);
    }
}
