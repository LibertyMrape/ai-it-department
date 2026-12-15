using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiItDepartment.Core.Reporting;
using AiItDepartment.Core.Sizing;
using AiItDepartment.Core;

namespace AiItDepartment.Core.Agent;

public sealed record AgentResponse(
    string Reply,
    Intent? Intent,
    string Mode,
    IReadOnlyList<string> ToolsUsed,
    AgentReport? Report,
    string? PlannerReason);

/// <summary>
/// The "IT person". Uses an LLM with function calling when configured, otherwise (or on any LLM failure) the
/// deterministic rule-based planner. Both paths execute the same real tools.
/// </summary>
public sealed class ItAgent(AgentToolbox tools, IIntentPlanner planner, ILlmClient? llm = null)
{
    public const string SystemPrompt =
        $"You are '{Brand.Name}', a friendly, practical IT technician for small businesses in Africa that have no IT staff. " +
        "Always use the provided tools to measure or calculate instead of guessing. Explain results in plain language, " +
        "lead with the verdict, give at most 5 concrete fix steps, mention costs in the catalogue currency. " +
        "Never scan ports unless the user explicitly confirms they own or are authorised to test the host.";

    public bool LlmEnabled => llm is not null;

    public string? LlmModel => llm?.Model;

    /// <summary>Direct access to the tools for structured (form-based) requests.</summary>
    public AgentToolbox Tools => tools;

    public async Task<AgentResponse> HandleAsync(string message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return new AgentResponse(AgentToolbox.HelpText, Intent.Help, "rules", [], null, "Empty message");
        }

        if (llm is not null)
        {
            try
            {
                return await HandleWithLlmAsync(message, llm, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
            {
                var fallback = await HandleWithRulesAsync(message, ct).ConfigureAwait(false);
                return fallback with
                {
                    Mode = "rules (LLM unavailable)",
                    PlannerReason = $"LLM error: {ex.Message}. {fallback.PlannerReason}",
                };
            }
        }

        return await HandleWithRulesAsync(message, ct).ConfigureAwait(false);
    }

    public async Task<AgentResponse> HandleWithRulesAsync(string message, CancellationToken ct = default)
    {
        var plan = planner.Plan(message);
        var result = await ExecutePlanAsync(plan, message, ct).ConfigureAwait(false);
        return new AgentResponse(result?.ChatText ?? AgentToolbox.HelpText, plan.Intent, "rules",
            result is null ? [] : [result.Tool], result?.Report, plan.Reason);
    }

    public async Task<ToolResult?> ExecutePlanAsync(AgentPlan plan, string message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        switch (plan.Intent)
        {
            case Intent.NetworkDiagnosis:
                return await tools.RunNetworkAsync(ParseDouble(plan.Arg("expectedDownMbps")), ct).ConfigureAwait(false);
            case Intent.Sizing:
                var (q, assumed) = BuildQuestionnaire(plan.Arguments);
                return tools.Size(q, assumed);
            case Intent.SecurityScan:
                return await tools.CheckSecurityAsync(plan.Arg("domain")!, plan.Arg("scanPorts") == "true", plan.Arg("ownershipConfirmed") == "true", ct).ConfigureAwait(false);
            case Intent.SecurityChecklist:
                return AgentToolbox.Checklist(ChecklistParser.Parse(message));
            case Intent.ListPlans:
                return tools.ListPlans();
            default:
                return null;
        }
    }

    /// <summary>Builds a questionnaire from extracted arguments, filling sensible defaults and reporting which were assumed.</summary>
    public static (SizingQuestionnaire Questionnaire, IReadOnlyList<string> Assumed) BuildQuestionnaire(IReadOnlyDictionary<string, string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var assumed = new List<string>();
        int I(string key, int fallback)
        {
            if (args.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
            assumed.Add(key);
            return fallback;
        }

        var staff = I("staff", 5);
        var q = new SizingQuestionnaire
        {
            Staff = staff,
            Devices = I("devices", (int)Math.Ceiling(staff * 1.5)),
            VideoCallsPerDay = I("videoCallsPerDay", Math.Max(1, staff / 2)),
            CloudApps = I("cloudApps", 3),
            PosTerminals = args.TryGetValue("posTerminals", out var pos) ? int.Parse(pos, CultureInfo.InvariantCulture) : 0,
            CctvCameras = args.TryGetValue("cctvCameras", out var cams) ? int.Parse(cams, CultureInfo.InvariantCulture) : 0,
            CctvCloudRecording = args.TryGetValue("cctvCloudRecording", out var cr) && cr == "true",
            BackupGbPerDay = ParseDouble(args.GetValueOrDefault("backupGbPerDay")) ?? 0,
            AvailableTechnologies = args.TryGetValue("availableTechnologies", out var t) ? t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [],
        };
        return (q, assumed);
    }

    private async Task<AgentResponse> HandleWithLlmAsync(string message, ILlmClient client, CancellationToken ct)
    {
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = SystemPrompt },
            new JsonObject { ["role"] = "user", ["content"] = message },
        };
        var toolDefs = ToolDefinitions.All();
        var used = new List<string>();
        AgentReport? lastReport = null;
        Intent? lastIntent = null;

        for (var round = 0; round < 4; round++)
        {
            var reply = await client.CompleteAsync(messages, toolDefs, ct).ConfigureAwait(false);
            var calls = reply["tool_calls"]?.AsArray();
            if (calls is null || calls.Count == 0)
            {
                var text = reply["content"]?.GetValue<string>() ?? string.Empty;
                return new AgentResponse(text, lastIntent ?? Intent.Help, $"llm ({client.Model})", used, lastReport,
                    used.Count == 0 ? "LLM answered directly" : $"LLM called {string.Join(", ", used)}");
            }

            messages.Add(reply.DeepClone());
            foreach (var call in calls)
            {
                var id = call!["id"]!.GetValue<string>();
                var name = call["function"]!["name"]!.GetValue<string>();
                var rawArgs = call["function"]!["arguments"]?.GetValue<string>();
                var args = string.IsNullOrWhiteSpace(rawArgs) ? new JsonObject() : JsonNode.Parse(rawArgs)?.AsObject() ?? new JsonObject();
                var (result, intent) = await ExecuteToolCallAsync(name, args, ct).ConfigureAwait(false);
                used.Add(name);
                lastIntent = intent;
                lastReport = result.Report ?? lastReport;
                var content = result.Report is null ? result.ChatText : ReportRenderer.ToMarkdown(result.Report);
                messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = content.Length > 8000 ? content[..8000] : content });
            }
        }

        throw new InvalidOperationException("LLM did not finish within the tool-call budget.");
    }

    internal async Task<(ToolResult Result, Intent Intent)> ExecuteToolCallAsync(string name, JsonObject args, CancellationToken ct)
    {
        switch (name)
        {
            case AgentToolbox.NetworkTool:
                return (await tools.RunNetworkAsync(args["expectedDownMbps"]?.GetValue<double>(), ct).ConfigureAwait(false), Intent.NetworkDiagnosis);
            case AgentToolbox.SizingTool:
                var dict = args.Where(kv => kv.Value is not null)
                    .ToDictionary(kv => kv.Key, kv => kv.Value is JsonArray a ? string.Join(',', a.Select(x => x!.GetValue<string>())) : kv.Value!.ToString(), StringComparer.OrdinalIgnoreCase);
                var (q, _) = BuildQuestionnaire(dict);
                return (tools.Size(q), Intent.Sizing);
            case AgentToolbox.SecurityTool:
                var scan = args["scanPorts"]?.GetValue<bool>() == true;
                var owned = args["ownershipConfirmed"]?.GetValue<bool>() == true;
                return (await tools.CheckSecurityAsync(args["domain"]!.GetValue<string>(), scan, owned, ct).ConfigureAwait(false), Intent.SecurityScan);
            case AgentToolbox.ChecklistTool:
                var answers = args["answers"] is JsonObject o
                    ? o.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<bool>())
                    : [];
                return (AgentToolbox.Checklist(answers), Intent.SecurityChecklist);
            case AgentToolbox.PlansTool:
                return (tools.ListPlans(), Intent.ListPlans);
            default:
                throw new KeyNotFoundException($"Unknown tool '{name}'.");
        }
    }

    private static double? ParseDouble(string? s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}
