using System.Text.Json.Nodes;
using AiItDepartment.Core.Agent;

namespace AiItDepartment.Tests;

public class ItAgentRulesTests
{
    [Fact]
    public async Task SecurityQuestion_RunsSecurityToolAndProducesReport()
    {
        var res = await TestData.Agent().HandleAsync("Is example.com secure?");

        Assert.Equal(Intent.SecurityScan, res.Intent);
        Assert.Equal("rules", res.Mode);
        Assert.Equal([AgentToolbox.SecurityTool], res.ToolsUsed);
        Assert.Equal("security", res.Report!.Kind);
        Assert.Contains("example.com", res.Reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SizingQuestion_UsesExtractedNumbersAndMentionsAssumptions()
    {
        var res = await TestData.Agent().HandleAsync("What internet do we need for 12 staff and 4 cameras?");

        Assert.Equal(Intent.Sizing, res.Intent);
        Assert.Equal("sizing", res.Report!.Kind);
        Assert.Contains("Assumed defaults", res.Reply, StringComparison.Ordinal);
        Assert.Contains(res.Report.Sections[0].Facts, f => f.Key == "Staff" && f.Value == "12");
    }

    [Fact]
    public async Task SlowInternet_RunsNetworkDiagnosisThroughProbe()
    {
        var probe = new FakeNetworkProbe { DnsMs = 400 };
        var res = await TestData.Agent(net: probe).HandleAsync("why is the internet so slow?");

        Assert.Equal(Intent.NetworkDiagnosis, res.Intent);
        Assert.Contains("Slow DNS lookups", res.Reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostedPortal_AnswersSlowInternetFromOfficeAgents_NotTheServer()
    {
        var probe = new FakeNetworkProbe { DnsMs = 400 };
        var options = new AgentOptions(AllowLocalNetworkTest: false, OfficeContext: "- **Main office**: Degraded 5 min ago, 3.1 Mbps download");
        var res = await TestData.Agent(net: probe).HandleAsync("why is the internet so slow?", options);

        Assert.Equal(Intent.NetworkDiagnosis, res.Intent);
        Assert.Contains("Main office", res.Reply, StringComparison.Ordinal);
        Assert.DoesNotContain("Slow DNS lookups", res.Reply, StringComparison.Ordinal);
        Assert.Equal([AgentOptions.OfficeReportsTool], res.ToolsUsed);
    }

    [Fact]
    public void OfficeNetworkAnswer_WithoutAgents_ExplainsHowToInstallOne()
    {
        var text = ItAgent.OfficeNetworkAnswer(null);
        Assert.Contains("office agent", text, StringComparison.Ordinal);
        Assert.Contains("Restart the router", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PortScanWithoutConsent_WarnsAndOnlyRunsPassiveChecks()
    {
        var sec = FakeSecurityProbe.WellConfigured("mybiz.co.za");
        var res = await TestData.Agent(sec: sec).HandleAsync("scan the open ports on mybiz.co.za");

        Assert.Contains("only permitted on systems you own", res.Reply, StringComparison.Ordinal);
        Assert.Empty(sec.PortsProbed);
        Assert.NotNull(res.Report);
    }

    [Fact]
    public async Task PortScanWithConsent_ProbesPorts()
    {
        var sec = FakeSecurityProbe.WellConfigured("mybiz.co.za");
        await TestData.Agent(sec: sec).HandleAsync("scan the open ports on mybiz.co.za - I own this server");

        Assert.NotEmpty(sec.PortsProbed);
    }

    [Fact]
    public async Task ChecklistWithoutAnswers_ListsQuestions()
    {
        var res = await TestData.Agent().HandleAsync("run the security checklist");

        Assert.Equal(Intent.SecurityChecklist, res.Intent);
        Assert.Null(res.Report);
        Assert.Contains("Multi-factor authentication", res.Reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChecklistWithAnswers_Scores()
    {
        var res = await TestData.Agent().HandleAsync("security checklist: we have MFA and antivirus but no backups");

        Assert.Equal("checklist", res.Report!.Kind);
        Assert.Contains("25/100", res.Reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmptyMessage_ReturnsHelp() =>
        Assert.Equal(Intent.Help, (await TestData.Agent().HandleAsync("   ")).Intent);
}

public class ItAgentLlmTests
{
    [Fact]
    public async Task Llm_ToolCall_IsExecutedAndResultFedBack()
    {
        var llm = new ScriptedLlm(
            ScriptedLlm.ToolCall(AgentToolbox.SizingTool, """{"staff":20,"cctvCameras":8,"posTerminals":1}"""),
            ScriptedLlm.Text("For 20 staff I recommend fibre with LTE failover."));
        var agent = TestData.Agent(llm: llm);

        var res = await agent.HandleAsync("we're growing to 20 people, what connection should we get?");

        Assert.Equal("llm (scripted-test-model)", res.Mode);
        Assert.Equal(Intent.Sizing, res.Intent);
        Assert.Equal([AgentToolbox.SizingTool], res.ToolsUsed);
        Assert.Equal("For 20 staff I recommend fibre with LTE failover.", res.Reply);
        Assert.NotNull(res.Report);

        // Second request must contain the tool result message with the real calculation.
        var second = llm.Requests[1];
        var toolMsg = second.Last()!.AsObject();
        Assert.Equal("tool", toolMsg["role"]!.GetValue<string>());
        Assert.Equal("call_1", toolMsg["tool_call_id"]!.GetValue<string>());
        Assert.Contains("Bandwidth calculation", toolMsg["content"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("system", llm.Requests[0][0]!["role"]!.GetValue<string>());
    }

    [Fact]
    public async Task Llm_Failure_FallsBackToRules()
    {
        var res = await TestData.Agent(llm: new ScriptedLlm()).HandleAsync("Is example.com secure?");

        Assert.Equal("rules (LLM unavailable)", res.Mode);
        Assert.Equal(Intent.SecurityScan, res.Intent);
        Assert.Contains("LLM error", res.PlannerReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Llm_UnknownTool_FallsBackToRules()
    {
        var llm = new ScriptedLlm(ScriptedLlm.ToolCall("format_hard_drive", "{}"));
        var res = await TestData.Agent(llm: llm).HandleAsync("show me the available plans");

        Assert.Equal("rules (LLM unavailable)", res.Mode);
        Assert.Equal(Intent.ListPlans, res.Intent);
    }

    [Fact]
    public void ToolDefinitions_AreValidFunctionSchemas()
    {
        var tools = ToolDefinitions.All();

        Assert.Equal(5, tools.Count);
        Assert.All(tools, t =>
        {
            Assert.Equal("function", t!["type"]!.GetValue<string>());
            Assert.Equal("object", t["function"]!["parameters"]!["type"]!.GetValue<string>());
        });
        Assert.Contains(tools, t => t!["function"]!["name"]!.GetValue<string>() == AgentToolbox.SecurityTool);
    }

    [Fact]
    public void LlmOptions_AbsentKey_MeansOfflineMode()
    {
        var before = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("OPENAI_API_KEY", null);
            Assert.Null(LlmOptions.FromEnvironment());
            Assert.Null(AgentFactory.LlmFromEnvironment());
        }
        finally
        {
            Environment.SetEnvironmentVariable("OPENAI_API_KEY", before);
        }
    }

    [Fact]
    public async Task JsonArgs_ForChecklistTool_AreParsed()
    {
        var args = JsonNode.Parse("""{"answers":{"mfa":true,"backups":true}}""")!.AsObject();
        var (result, intent) = await TestData.Agent().ExecuteToolCallAsync(AgentToolbox.ChecklistTool, args, default);

        Assert.Equal(Intent.SecurityChecklist, intent);
        Assert.Contains("30/100", result.ChatText, StringComparison.Ordinal);
    }
}
