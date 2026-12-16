using System.Globalization;
using System.Net;
using System.Text;
using AiItDepartment.Core;

namespace AiItDepartment.Core.Reporting;

public enum ReportFormat
{
    Markdown,
    Html,
}

/// <summary>Turns an <see cref="AgentReport"/> into a downloadable Markdown or standalone HTML document.</summary>
public static class ReportRenderer
{
    public static string Render(AgentReport report, ReportFormat format) => format switch
    {
        ReportFormat.Html => ToHtml(report),
        _ => ToMarkdown(report),
    };

    public static string SeverityIcon(Severity s) => s switch
    {
        Severity.Good => "✅",
        Severity.Info => "ℹ️",
        Severity.Warning => "⚠️",
        Severity.Critical => "🛑",
        _ => "•",
    };

    public static string ToMarkdown(AgentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(report.Title).AppendLine();
        sb.Append("_Generated ").Append(report.GeneratedAt.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture))
          .AppendLine($" by {Brand.Name}_").AppendLine();
        sb.AppendLine(report.Summary).AppendLine();

        foreach (var section in report.Sections)
        {
            sb.Append("## ").AppendLine(section.Heading).AppendLine();
            if (!string.IsNullOrWhiteSpace(section.Body))
            {
                sb.AppendLine(section.Body).AppendLine();
            }

            if (section.Bullets.Count > 0)
            {
                foreach (var b in section.Bullets)
                {
                    sb.Append("- ").AppendLine(b);
                }

                sb.AppendLine();
            }

            if (section.Facts.Count > 0)
            {
                sb.AppendLine("| Item | Value |").AppendLine("|---|---|");
                foreach (var (k, v) in section.Facts)
                {
                    sb.Append("| ").Append(EscapeCell(k)).Append(" | ").Append(EscapeCell(v)).AppendLine(" |");
                }

                sb.AppendLine();
            }

            if (section.TableHeaders is { Count: > 0 } headers)
            {
                sb.Append("| ").Append(string.Join(" | ", headers.Select(EscapeCell))).AppendLine(" |");
                sb.Append('|').Append(string.Concat(headers.Select(_ => "---|"))).AppendLine();
                foreach (var row in section.TableRows)
                {
                    sb.Append("| ").Append(string.Join(" | ", row.Select(EscapeCell))).AppendLine(" |");
                }

                sb.AppendLine();
            }

            foreach (var f in section.Findings)
            {
                sb.Append("### ").Append(SeverityIcon(f.Severity)).Append(' ').AppendLine(f.Title).AppendLine();
                sb.AppendLine(f.Detail).AppendLine();
                if (f.FixSteps.Count > 0)
                {
                    sb.AppendLine("**How to fix:**").AppendLine();
                    for (var i = 0; i < f.FixSteps.Count; i++)
                    {
                        sb.Append(i + 1).Append(". ").AppendLine(f.FixSteps[i]);
                    }

                    sb.AppendLine();
                }
            }
        }

        return sb.ToString().ReplaceLineEndings("\n").TrimEnd() + "\n";
    }

    public static string ToHtml(AgentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>")
          .AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\">")
          .Append("<title>").Append(E(report.Title)).AppendLine("</title>")
          .AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">")
          .AppendLine("<style>")
          .AppendLine("body{font-family:system-ui,-apple-system,Segoe UI,Roboto,sans-serif;max-width:860px;margin:2rem auto;padding:0 1rem;color:#0f172a;line-height:1.55}")
          .AppendLine("h1{color:#4338ca}h2{border-bottom:2px solid #e2e8f0;padding-bottom:.25rem;margin-top:2rem}")
          .AppendLine("table{border-collapse:collapse;width:100%;margin:.75rem 0}td,th{border:1px solid #e2e8f0;padding:.4rem .6rem;text-align:left}th{background:#f1f5f9}")
          .AppendLine(".finding{border-left:4px solid #94a3b8;background:#f8fafc;padding:.6rem 1rem;margin:.75rem 0;border-radius:6px}")
          .AppendLine(".Good{border-color:#16a34a}.Info{border-color:#0284c7}.Warning{border-color:#d97706}.Critical{border-color:#dc2626}")
          .AppendLine(".meta{color:#64748b;font-size:.9rem}")
          .AppendLine("</style></head><body>");
        sb.Append("<h1>").Append(E(report.Title)).AppendLine("</h1>");
        sb.Append("<p class=\"meta\">Generated ")
          .Append(E(report.GeneratedAt.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)))
          .AppendLine($" by {Brand.Name}</p>");
        sb.Append("<p>").Append(E(report.Summary)).AppendLine("</p>");

        foreach (var section in report.Sections)
        {
            sb.Append("<h2>").Append(E(section.Heading)).AppendLine("</h2>");
            if (!string.IsNullOrWhiteSpace(section.Body))
            {
                sb.Append("<p>").Append(E(section.Body)).AppendLine("</p>");
            }

            if (section.Bullets.Count > 0)
            {
                sb.Append("<ul>");
                foreach (var b in section.Bullets)
                {
                    sb.Append("<li>").Append(E(b)).Append("</li>");
                }

                sb.AppendLine("</ul>");
            }

            if (section.Facts.Count > 0)
            {
                sb.AppendLine("<table><tr><th>Item</th><th>Value</th></tr>");
                foreach (var (k, v) in section.Facts)
                {
                    sb.Append("<tr><td>").Append(E(k)).Append("</td><td>").Append(E(v)).AppendLine("</td></tr>");
                }

                sb.AppendLine("</table>");
            }

            if (section.TableHeaders is { Count: > 0 } headers)
            {
                sb.Append("<table><tr>");
                foreach (var h in headers)
                {
                    sb.Append("<th>").Append(E(h)).Append("</th>");
                }

                sb.AppendLine("</tr>");
                foreach (var row in section.TableRows)
                {
                    sb.Append("<tr>");
                    foreach (var c in row)
                    {
                        sb.Append("<td>").Append(E(c)).Append("</td>");
                    }

                    sb.AppendLine("</tr>");
                }

                sb.AppendLine("</table>");
            }

            foreach (var f in section.Findings)
            {
                sb.Append("<div class=\"finding ").Append(f.Severity).Append("\"><strong>")
                  .Append(SeverityIcon(f.Severity)).Append(' ').Append(E(f.Title)).Append("</strong><p>")
                  .Append(E(f.Detail)).Append("</p>");
                if (f.FixSteps.Count > 0)
                {
                    sb.Append("<ol>");
                    foreach (var step in f.FixSteps)
                    {
                        sb.Append("<li>").Append(E(step)).Append("</li>");
                    }

                    sb.Append("</ol>");
                }

                sb.AppendLine("</div>");
            }
        }

        sb.AppendLine("</body></html>");
        return sb.ToString().ReplaceLineEndings("\n");
    }

    private static string EscapeCell(string s) => s.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
