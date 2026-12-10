namespace AiItDepartment.Core.Agent;

public enum Intent
{
    Help,
    NetworkDiagnosis,
    Sizing,
    SecurityScan,
    SecurityChecklist,
    ListPlans,
}

/// <summary>A decision about which tool to run, with arguments extracted from the user's message.</summary>
public sealed record AgentPlan(Intent Intent, double Confidence, IReadOnlyDictionary<string, string> Arguments, string Reason)
{
    public string? Arg(string key) => Arguments.TryGetValue(key, out var v) ? v : null;
}

/// <summary>Chooses a tool for a user message.</summary>
public interface IIntentPlanner
{
    AgentPlan Plan(string message);
}
