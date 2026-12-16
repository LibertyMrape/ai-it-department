using AiItDepartment.Core.Network;
using AiItDepartment.Core.Security;
using AiItDepartment.Core.Sizing;

namespace AiItDepartment.Core.Agent;

/// <summary>Composition root shared by the API and CLI.</summary>
public static class AgentFactory
{
    public static ItAgent Create(
        DiagnosticsOptions diagnostics,
        PlanCatalogue catalogue,
        INetworkProbe? networkProbe = null,
        ISecurityProbe? securityProbe = null,
        ILlmClient? llm = null,
        IHostGuard? hostGuard = null)
    {
        var net = networkProbe ?? new SystemNetworkProbe();
        var toolbox = new AgentToolbox(
            opts => new NetworkDiagnosticsService(net, opts),
            diagnostics,
            new SecurityScanService(securityProbe ?? new SystemSecurityProbe(), guard: hostGuard),
            new PlanSelector(catalogue));
        return new ItAgent(toolbox, new RuleBasedPlanner(), llm);
    }

    /// <summary>Returns an OpenAI-compatible client when OPENAI_API_KEY is set, otherwise null (offline mode).</summary>
    public static ILlmClient? LlmFromEnvironment(HttpClient? http = null)
    {
        var options = LlmOptions.FromEnvironment();
        return options is null ? null : new OpenAiCompatibleClient(http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) }, options);
    }
}
