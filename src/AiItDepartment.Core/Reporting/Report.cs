namespace AiItDepartment.Core.Reporting;

/// <summary>How serious a finding is. Ordered from least to most severe.</summary>
public enum Severity
{
    Good = 0,
    Info = 1,
    Warning = 2,
    Critical = 3,
}

/// <summary>A single diagnosis with plain-language fix steps a non-technical owner can follow.</summary>
public sealed record Finding(Severity Severity, string Title, string Detail, IReadOnlyList<string> FixSteps)
{
    public static Finding Ok(string title, string detail) => new(Severity.Good, title, detail, []);
}

/// <summary>A section of a report: optional key/value facts, an optional table and findings.</summary>
public sealed class ReportSection
{
    public required string Heading { get; init; }
    public string? Body { get; init; }
    public IReadOnlyList<string> Bullets { get; init; } = [];
    public IReadOnlyList<KeyValuePair<string, string>> Facts { get; init; } = [];
    public IReadOnlyList<string>? TableHeaders { get; init; }
    public IReadOnlyList<IReadOnlyList<string>> TableRows { get; init; } = [];
    public IReadOnlyList<Finding> Findings { get; init; } = [];
}

/// <summary>Renderer-agnostic report produced by every tool (Markdown / HTML renderers consume this).</summary>
public sealed class AgentReport
{
    public required string Title { get; init; }
    public required string Summary { get; init; }
    public string Kind { get; init; } = "general";
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.UtcNow;
    public IReadOnlyList<ReportSection> Sections { get; init; } = [];

    public IEnumerable<Finding> AllFindings => Sections.SelectMany(s => s.Findings);

    public Severity WorstSeverity =>
        AllFindings.Select(f => f.Severity).DefaultIfEmpty(Severity.Good).Max();
}
