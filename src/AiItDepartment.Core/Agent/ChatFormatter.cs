using System.Text;
using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Core.Agent;

/// <summary>Condenses a full report into a short chat reply (top issues + first fix steps).</summary>
public static class ChatFormatter
{
    public static string FromReport(AgentReport report, string icon, int maxFindings = 3, string? factsSection = null, Severity minSeverity = Severity.Warning)
    {
        ArgumentNullException.ThrowIfNull(report);
        var sb = new StringBuilder();
        sb.Append(icon).Append(" **").Append(report.Title).AppendLine("**").AppendLine();
        sb.AppendLine(report.Summary);

        if (factsSection is not null && report.Sections.FirstOrDefault(s => s.Heading == factsSection) is { Facts.Count: > 0 } facts)
        {
            sb.AppendLine().AppendLine("| Check | Result |").AppendLine("|---|---|");
            foreach (var (k, v) in facts.Facts)
            {
                sb.Append("| ").Append(k).Append(" | ").Append(v).AppendLine(" |");
            }
        }

        var top = report.AllFindings
            .Where(f => f.Severity >= minSeverity)
            .OrderByDescending(f => f.Severity)
            .Take(maxFindings)
            .ToList();
        if (top.Count > 0)
        {
            sb.AppendLine();
            foreach (var f in top)
            {
                sb.Append("- ").Append(ReportRenderer.SeverityIcon(f.Severity)).Append(" **").Append(f.Title).Append("** — ").AppendLine(f.Detail);
                foreach (var step in f.FixSteps.Take(2))
                {
                    sb.Append("  - ").AppendLine(step);
                }
            }
        }
        else if (maxFindings > 0)
        {
            var good = report.AllFindings.Where(f => f.Severity == Severity.Good).Take(3).Select(f => f.Title).ToList();
            if (good.Count > 0)
            {
                sb.AppendLine().Append("✅ ").AppendLine(string.Join(" · ", good));
            }
        }

        return sb.ToString().ReplaceLineEndings("\n").TrimEnd();
    }
}
