using AiItDepartment.Core.Agent;

namespace AiItDepartment.Api;

public sealed record ChatRequest(string Message);

public sealed record ChatResponse(
    string Reply,
    Intent? Intent,
    string Mode,
    IReadOnlyList<string> ToolsUsed,
    string? ReportId,
    string? ReportTitle,
    string? PlannerReason);

public sealed record DiagnoseRequest(double? ExpectedDownMbps, bool? RunThroughput, List<string>? PingHosts);

public sealed record SecureRequest(string Domain, bool ScanPorts = false, bool OwnershipConfirmed = false);

public sealed record ChecklistRequest(Dictionary<string, bool>? Answers);

public sealed record ApiError(string Error);

/// <summary>Uniform response for structured tool endpoints, mirroring <see cref="ChatResponse"/> plus raw data.</summary>
public sealed record ToolResponse(string Reply, Intent Intent, string Tool, string? ReportId, string? ReportTitle, object? Data)
{
    public static ToolResponse From(ToolResult result, ReportStore store, Intent intent)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(store);
        return new ToolResponse(result.ChatText, intent, result.Tool, result.Report is null ? null : store.Add(result.Report), result.Report?.Title, result.Data);
    }
}
