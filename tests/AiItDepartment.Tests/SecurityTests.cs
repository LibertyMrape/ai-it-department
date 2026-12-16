using AiItDepartment.Core.Reporting;
using AiItDepartment.Core.Security;

namespace AiItDepartment.Tests;

public class HeaderGradingTests
{
    private static Dictionary<string, string> H(params (string K, string V)[] items) =>
        items.ToDictionary(i => i.K, i => i.V, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void AllStrongHeaders_Score100()
    {
        var grades = SecurityAnalyzer.GradeHeaders(FakeSecurityProbe.WellConfigured().Headers);

        Assert.Equal(100, SecurityAnalyzer.HeaderScore(grades));
        Assert.All(grades, g => Assert.Equal(g.MaxPoints, g.Points));
    }

    [Fact]
    public void NoHeaders_Score0_WithAdviceForEach()
    {
        var grades = SecurityAnalyzer.GradeHeaders(H());

        Assert.Equal(0, SecurityAnalyzer.HeaderScore(grades));
        Assert.All(grades, g => Assert.False(string.IsNullOrWhiteSpace(g.Advice)));
        Assert.Equal(6, grades.Count);
    }

    [Fact]
    public void ShortHstsMaxAge_GetsHalfCredit()
    {
        var g = SecurityAnalyzer.GradeHeaders(H(("Strict-Transport-Security", "max-age=3600"))).Single(x => x.Header == "Strict-Transport-Security");

        Assert.Equal(12, g.Points);
        Assert.Contains("15552000", g.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public void CspWithUnsafeInline_IsPartial_AndFrameAncestorsSatisfiesXfo()
    {
        var grades = SecurityAnalyzer.GradeHeaders(H(("Content-Security-Policy", "default-src 'self' 'unsafe-inline'; frame-ancestors 'self'")));

        Assert.Equal(15, grades.Single(x => x.Header == "Content-Security-Policy").Points);
        Assert.Equal(15, grades.Single(x => x.Header == "X-Frame-Options").Points);
    }

    [Fact]
    public void HeaderNames_AreCaseInsensitive()
    {
        var grades = SecurityAnalyzer.GradeHeaders(H(("x-content-type-options", "nosniff")));

        Assert.Equal(15, grades.Single(x => x.Header == "X-Content-Type-Options").Points);
    }

    [Theory]
    [InlineData(95, "A")]
    [InlineData(90, "A")]
    [InlineData(85, "B")]
    [InlineData(70, "C")]
    [InlineData(61, "D")]
    [InlineData(10, "F")]
    public void Grade_Boundaries(double pct, string grade) => Assert.Equal(grade, SecurityAnalyzer.Grade(pct));
}

public class EmailAndTlsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("v=spf1 include:x -all", 12, Severity.Good)]
    [InlineData("v=spf1 include:x ~all", 10, Severity.Info)]
    [InlineData("v=spf1 include:x ?all", 6, Severity.Warning)]
    [InlineData("v=spf1 +all", 2, Severity.Critical)]
    public void Spf_IsGradedByAllMechanism(string record, int score, Severity severity)
    {
        var r = SecurityAnalyzer.AnalyzeSpf([record, "unrelated=txt"], "x.com");

        Assert.Equal(score, r.Score);
        Assert.Equal(severity, r.Findings.Single().Severity);
    }

    [Fact]
    public void Spf_MissingAndDuplicate()
    {
        Assert.Equal(0, SecurityAnalyzer.AnalyzeSpf([], "x.com").Score);
        Assert.Equal(Severity.Critical, SecurityAnalyzer.AnalyzeSpf(["v=spf1 -all", "v=spf1 ~all"], "x.com").Findings.Single().Severity);
    }

    [Theory]
    [InlineData("v=DMARC1; p=reject", 13)]
    [InlineData("v=DMARC1; p=quarantine; pct=100", 11)]
    [InlineData("v=DMARC1; p=none; rua=mailto:a@b.c", 6)]
    public void Dmarc_PolicyStrength(string record, int score) =>
        Assert.Equal(score, SecurityAnalyzer.AnalyzeDmarc([record], "x.com").Score);

    [Fact]
    public void Dmarc_Missing_SuggestsStarterRecord()
    {
        var r = SecurityAnalyzer.AnalyzeDmarc([], "shop.co.za");

        Assert.Equal(0, r.Score);
        Assert.Contains("_dmarc.shop.co.za", r.Findings.Single().FixSteps[0], StringComparison.Ordinal);
    }

    private static TlsInfo Tls(DateTimeOffset notAfter, string protocol = "TLS 1.3", bool chain = true) =>
        new("x.com", true, protocol, "CN=x.com", "CN=R11, O=Let's Encrypt", Now.AddDays(-60), notAfter, chain, true);

    [Fact]
    public void Tls_HealthyCertificate_FullScore()
    {
        var r = SecurityAnalyzer.AnalyzeTls(Tls(Now.AddDays(80)), Now);

        Assert.Equal(30, r.Score);
        Assert.DoesNotContain(r.Findings, f => f.Severity >= Severity.Warning);
    }

    [Theory]
    [InlineData(-3, Severity.Critical, "expired")]
    [InlineData(7, Severity.Critical, "expires very soon")]
    [InlineData(25, Severity.Warning, "within 30 days")]
    public void Tls_ExpiryWindows(int days, Severity severity, string titleFragment)
    {
        var f = SecurityAnalyzer.AnalyzeTls(Tls(Now.AddDays(days)), Now).Findings[0];

        Assert.Equal(severity, f.Severity);
        Assert.Contains(titleFragment, f.Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Tls_OldProtocolAndUntrustedChain_AreCritical()
    {
        var r = SecurityAnalyzer.AnalyzeTls(Tls(Now.AddDays(200), "TLS 1.0", chain: false), Now);

        Assert.Equal(5, r.Score);
        Assert.Contains(r.Findings, f => f.Title == "Outdated TLS protocol");
        Assert.Contains(r.Findings, f => f.Title == "Certificate not trusted");
    }

    [Fact]
    public void Tls_NoHttps_ScoresZero()
    {
        var r = SecurityAnalyzer.AnalyzeTls(new TlsInfo("x.com", false, null, null, null, null, null, false, false, "refused"), Now);

        Assert.Equal(0, r.Score);
        Assert.Equal("HTTPS not available", r.Findings.Single().Title);
    }

    [Fact]
    public void Ports_RdpOpen_IsCritical()
    {
        var r = SecurityAnalyzer.AnalyzePorts([new(443, "HTTPS", true, false), new(3389, "RDP", true, true), new(23, "Telnet", false, true)]);

        Assert.Equal(7, r.Score);
        Assert.Contains(r.Findings, f => f.Severity == Severity.Critical && f.Title.Contains("3389", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("example.com", "example.com")]
    [InlineData("  HTTPS://WWW.Example.com/path?x=1 ", "www.example.com")]
    [InlineData("shop.co.za:443", "shop.co.za")]
    [InlineData("not a domain", null)]
    [InlineData("localhost", null)]
    [InlineData("-bad-.com", null)]
    [InlineData("", null)]
    public void NormaliseDomain(string input, string? expected) =>
        Assert.Equal(expected, SecurityAnalyzer.NormaliseDomain(input));
}

public class SecurityScanServiceTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task WellConfiguredDomain_GetsGradeA()
    {
        var r = await new SecurityScanService(FakeSecurityProbe.WellConfigured(), Clock).ScanAsync("https://example.com/");

        Assert.Equal("example.com", r.Domain);
        Assert.Equal("A", r.Grade);
        Assert.Equal(100, r.ScorePercent);
        Assert.Null(r.Ports);
    }

    [Fact]
    public async Task BareDomain_GetsLowGrade_WithActionableFindings()
    {
        var probe = new FakeSecurityProbe { Redirects = false };
        var r = await new SecurityScanService(probe, Clock).ScanAsync("bare.example");

        Assert.Equal("F", r.Grade);
        var md = ReportRenderer.ToMarkdown(r.Report);
        Assert.Contains("No SPF record", md, StringComparison.Ordinal);
        Assert.Contains("No DMARC record", md, StringComparison.Ordinal);
        Assert.Contains("HTTP does not redirect to HTTPS", md, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MailRecords_AreLookedUpOnApexForWwwHost()
    {
        var probe = FakeSecurityProbe.WellConfigured("example.com");
        var r = await new SecurityScanService(probe, Clock).ScanAsync("www.example.com");

        Assert.NotEmpty(r.SpfTxt);
        Assert.NotEmpty(r.DmarcTxt);
    }

    [Fact]
    public async Task PortScan_WithoutOwnership_IsRefused()
    {
        var probe = FakeSecurityProbe.WellConfigured();
        var svc = new SecurityScanService(probe, Clock);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ScanAsync("example.com", new SecurityScanOptions { ScanPorts = true }));
        Assert.Contains("own", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(probe.PortsProbed);
    }

    [Fact]
    public async Task PortScan_WithOwnership_ChecksCommonPortsAndFlagsRisky()
    {
        var probe = FakeSecurityProbe.WellConfigured();
        probe.OpenPorts.UnionWith([443, 3389]);
        var r = await new SecurityScanService(probe, Clock).ScanAsync("example.com", new SecurityScanOptions { ScanPorts = true, OwnershipConfirmed = true });

        Assert.Equal(SecurityAnalyzer.CommonPorts.Count, probe.PortsProbed.Count);
        Assert.Contains(r.Ports!, p => p.Port == 3389 && p.Open && p.Risky);
        Assert.Contains(r.Report.AllFindings, f => f.Severity == Severity.Critical && f.Title.Contains("3389", StringComparison.Ordinal));
        Assert.Equal("C", r.Grade); // any critical finding caps the grade at C, however good the rest is
    }

    [Fact]
    public async Task InvalidDomain_Throws() =>
        await Assert.ThrowsAsync<ArgumentException>(() => new SecurityScanService(new FakeSecurityProbe(), Clock).ScanAsync("not a domain"));

    [Theory]
    [InlineData(HostCheck.NotFound, SecurityScanService.NotFoundMessage)]
    [InlineData(HostCheck.NotPublic, SecurityScanService.NotPublicMessage)]
    public async Task RefusedHost_GivesAPlainMessage(HostCheck check, string expected)
    {
        var svc = new SecurityScanService(new FakeSecurityProbe(), Clock, new FixedHostGuard(check));
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => svc.ScanAsync("example.co.zw"));
        Assert.Equal(expected, ex.UserMessage());
    }

    [Fact]
    public async Task Assistant_AnswersAnUnknownDomainInsteadOfFailing()
    {
        var svc = new SecurityScanService(new FakeSecurityProbe(), Clock, new FixedHostGuard(HostCheck.NotFound));
        var toolbox = new AiItDepartment.Core.Agent.AgentToolbox(_ => throw new InvalidOperationException(), new AiItDepartment.Core.Network.DiagnosticsOptions(),
            svc, new AiItDepartment.Core.Sizing.PlanSelector(TestData.Catalogue()));
        var r = await toolbox.CheckSecurityAsync("nosuchclinic.co.zw", false, false);
        Assert.Contains(SecurityScanService.NotFoundMessage, r.ChatText, StringComparison.Ordinal);
        Assert.DoesNotContain("Parameter", r.ChatText, StringComparison.Ordinal);
        Assert.Null(r.Report);
    }

    private sealed class FixedHostGuard(HostCheck result) : IHostGuard
    {
        public Task<bool> IsAllowedAsync(string host, CancellationToken ct = default) => Task.FromResult(result == HostCheck.Allowed);
        public Task<HostCheck> CheckAsync(string host, CancellationToken ct = default) => Task.FromResult(result);
    }
}

public class ChecklistTests
{
    [Fact]
    public void Weights_SumTo100() => Assert.Equal(100, SecurityChecklist.Items.Sum(i => i.Weight));

    [Fact]
    public void Score_MissingItemsOrderedByImpact()
    {
        var r = SecurityChecklist.Score(new Dictionary<string, bool> { ["mfa"] = true, ["antivirus"] = true, ["updates"] = false });

        Assert.Equal(25, r.Score);
        Assert.Equal("F", r.Grade);
        Assert.Equal("backups", r.Missing[0].Id);
        Assert.True(r.Missing.Zip(r.Missing.Skip(1)).All(p => p.First.Weight >= p.Second.Weight));
    }

    [Fact]
    public void Score_AllYes_IsA() =>
        Assert.Equal("A", SecurityChecklist.Score(SecurityChecklist.Items.ToDictionary(i => i.Id, _ => true)).Grade);
}
