using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Core.Monitoring;

/// <summary>What an office agent sends after each network check. Holds measurements only, never files or personal data.</summary>
public sealed record AgentHeartbeat(
    string AgentVersion,
    string Hostname,
    string Os,
    string Verdict,
    string Summary,
    double? LatencyMs,
    double? LossPercent,
    double? DownloadMbps,
    double? RouterLossPercent,
    IReadOnlyList<string>? SupportedFixes,
    AgentReport? Report);

/// <summary>A fix the server asks the agent to run. Only an allow-listed id and agent-produced rollback data travel.</summary>
public sealed record AgentJob(Guid Id, string FixId, IReadOnlyDictionary<string, string>? Parameters);

public sealed record AgentJobResult(string Status, string Message, IReadOnlyDictionary<string, string>? RollbackData);

public sealed record AgentHeartbeatResponse(int NextCheckSeconds, string OfficeName);
