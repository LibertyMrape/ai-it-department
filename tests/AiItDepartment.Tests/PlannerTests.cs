using AiItDepartment.Core.Agent;

namespace AiItDepartment.Tests;

public class RuleBasedPlannerTests
{
    private readonly RuleBasedPlanner _planner = new();

    [Theory]
    [InlineData("Why is our internet so slow today?", Intent.NetworkDiagnosis)]
    [InlineData("calls keep dropping on Wi-Fi", Intent.NetworkDiagnosis)]
    [InlineData("our ping is terrible and pages take ages", Intent.NetworkDiagnosis)]
    [InlineData("Can you run a speed test?", Intent.NetworkDiagnosis)]
    [InlineData("What internet do we need for 15 staff and 4 cameras?", Intent.Sizing)]
    [InlineData("How much bandwidth for 20 employees with CCTV?", Intent.Sizing)]
    [InlineData("We are 8 people with 2 tills and 50 GB backup, which package should we get?", Intent.Sizing)]
    [InlineData("Is example.com secure?", Intent.SecurityScan)]
    [InlineData("check the SSL certificate for mybiz.co.za", Intent.SecurityScan)]
    [InlineData("does https://shop.example.org have SPF and DMARC?", Intent.SecurityScan)]
    [InlineData("Run the security checklist", Intent.SecurityChecklist)]
    [InlineData("how secure is my business?", Intent.SecurityChecklist)]
    [InlineData("is my website hacked?", Intent.SecurityChecklist)] // security intent without a domain → checklist
    [InlineData("show me the available plans", Intent.ListPlans)]
    [InlineData("hello", Intent.Help)]
    [InlineData("asdf qwerty", Intent.Help)]
    public void RoutesToExpectedIntent(string message, Intent expected) =>
        Assert.Equal(expected, _planner.Plan(message).Intent);

    [Fact]
    public void ExtractsSizingNumbers()
    {
        var plan = _planner.Plan("We have 12 staff, 4 CCTV cameras, 2 card machines, 20 GB backup and about 10 video calls a day. No fibre here.");

        Assert.Equal(Intent.Sizing, plan.Intent);
        Assert.Equal("12", plan.Arg("staff"));
        Assert.Equal("4", plan.Arg("cctvCameras"));
        Assert.Equal("2", plan.Arg("posTerminals"));
        Assert.Equal("20", plan.Arg("backupGbPerDay"));
        Assert.Equal("10", plan.Arg("videoCallsPerDay"));
        Assert.Equal("LTE,Satellite", plan.Arg("availableTechnologies"));
    }

    [Theory]
    [InlineData("check https://www.shop.co.za/contact please", "www.shop.co.za")]
    [InlineData("is Example.COM ok", "example.com")]
    [InlineData("email me at info@shop.co.za", null)]
    [InlineData("e.g. something", null)]
    public void ExtractsDomain(string text, string? expected) =>
        Assert.Equal(expected, RuleBasedPlanner.ExtractDomain(text));

    [Fact]
    public void PortScan_RequiresExplicitOwnershipPhrase()
    {
        var noConsent = _planner.Plan("scan the open ports on mybiz.co.za");
        var consent = _planner.Plan("scan the open ports on mybiz.co.za, I own this server");

        Assert.Equal("true", noConsent.Arg("scanPorts"));
        Assert.Equal("false", noConsent.Arg("ownershipConfirmed"));
        Assert.Equal("true", consent.Arg("ownershipConfirmed"));
    }

    [Fact]
    public void Plan_ExplainsItsDecision()
    {
        var plan = _planner.Plan("internet is slow, we have 10 staff");

        Assert.StartsWith("Matched", plan.Reason, StringComparison.Ordinal);
        Assert.InRange(plan.Confidence, 0.01, 1);
    }

    [Fact]
    public void BuildQuestionnaire_FillsDefaultsAndReportsAssumptions()
    {
        var (q, assumed) = ItAgent.BuildQuestionnaire(new Dictionary<string, string> { ["staff"] = "10", ["cctvCameras"] = "3" });

        Assert.Equal(10, q.Staff);
        Assert.Equal(15, q.Devices);           // 1.5 per staff
        Assert.Equal(5, q.VideoCallsPerDay);   // staff / 2
        Assert.Equal(3, q.CctvCameras);
        Assert.Contains("devices", assumed);
        Assert.DoesNotContain("staff", assumed);
    }
}

public class ChecklistParserTests
{
    [Fact]
    public void ParsesPositiveAndNegatedClauses()
    {
        var a = ChecklistParser.Parse("We have MFA and antivirus but no backups and no password manager");

        Assert.True(a["mfa"]);
        Assert.True(a["antivirus"]);
        Assert.False(a["backups"]);
        Assert.False(a["passwords"]);
    }

    [Fact]
    public void BackupTest_IsMoreSpecificThanBackups()
    {
        var a = ChecklistParser.Parse("we tested our backups last month");

        Assert.True(a["backup-test"]);
        Assert.False(a.ContainsKey("backups"));
    }

    [Fact]
    public void NoKeywords_ReturnsEmpty() => Assert.Empty(ChecklistParser.Parse("run the checklist"));
}
