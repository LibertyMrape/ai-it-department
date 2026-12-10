using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Api;

/// <summary>In-memory, bounded store so the UI can offer "Download report" links. Nothing is persisted to disk.</summary>
public sealed class ReportStore
{
    private const int Capacity = 200;
    private readonly ConcurrentDictionary<string, AgentReport> _reports = new();
    private readonly ConcurrentQueue<string> _order = new();

    public string Add(AgentReport report)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        _reports[id] = report;
        _order.Enqueue(id);
        while (_order.Count > Capacity && _order.TryDequeue(out var old))
        {
            _reports.TryRemove(old, out _);
        }

        return id;
    }

    public bool TryGet(string id, [NotNullWhen(true)] out AgentReport? report) => _reports.TryGetValue(id, out report);
}
