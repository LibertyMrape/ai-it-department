using AiItDepartment.Core.Reporting;
using Spectre.Console;

namespace AiItDepartment.Cli;

/// <summary>Renders any <see cref="AgentReport"/> to the terminal with Spectre.Console.</summary>
internal static class ConsoleReport
{
    public static void Write(AgentReport report)
    {
        var colour = SeverityColour(report.WorstSeverity);
        AnsiConsole.Write(new Panel(new Markup(Markup.Escape(report.Summary)))
            .Header($"[bold {colour}] {Markup.Escape(report.Title)} [/]")
            .BorderColor(Color.FromHex(colour == "green" ? "#22c55e" : colour == "yellow" ? "#eab308" : colour == "red" ? "#ef4444" : "#6366f1"))
            .RoundedBorder()
            .Expand());

        foreach (var section in report.Sections)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule($"[bold slateblue1]{Markup.Escape(section.Heading)}[/]").LeftJustified());
            if (!string.IsNullOrWhiteSpace(section.Body))
            {
                AnsiConsole.MarkupLine($"[grey]{Markup.Escape(section.Body)}[/]");
            }

            foreach (var b in section.Bullets)
            {
                AnsiConsole.MarkupLine($"[slateblue1]•[/] {Markup.Escape(b)}");
            }

            if (section.Facts.Count > 0)
            {
                var t = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey).HideHeaders().AddColumn("k").AddColumn("v");
                foreach (var (k, v) in section.Facts)
                {
                    t.AddRow($"[grey]{Markup.Escape(k)}[/]", Markup.Escape(v));
                }

                AnsiConsole.Write(t);
            }

            if (section.TableHeaders is { Count: > 0 } headers)
            {
                var t = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
                foreach (var h in headers)
                {
                    t.AddColumn($"[bold]{Markup.Escape(h)}[/]");
                }

                foreach (var row in section.TableRows)
                {
                    t.AddRow([.. row.Select(c => Markup.Escape(c))]);
                }

                AnsiConsole.Write(t);
            }

            foreach (var f in section.Findings)
            {
                var c = SeverityColour(f.Severity);
                AnsiConsole.MarkupLine($"[{c}]{Label(f.Severity),-8}[/] [bold]{Markup.Escape(f.Title)}[/]");
                AnsiConsole.MarkupLine($"         [grey]{Markup.Escape(f.Detail)}[/]");
                for (var i = 0; i < f.FixSteps.Count; i++)
                {
                    AnsiConsole.MarkupLine($"         [{c}]{i + 1}.[/] {Markup.Escape(f.FixSteps[i])}");
                }
            }
        }

        AnsiConsole.WriteLine();
    }

    public static async Task SaveAsync(AgentReport report, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var format = path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
            ? ReportFormat.Html
            : ReportFormat.Markdown;
        await File.WriteAllTextAsync(path, ReportRenderer.Render(report, format));
        AnsiConsole.MarkupLine($"[green]Report saved:[/] {Markup.Escape(Path.GetFullPath(path))}");
    }

    public static string SeverityColour(Severity s) => s switch
    {
        Severity.Good => "green",
        Severity.Info => "deepskyblue1",
        Severity.Warning => "yellow",
        Severity.Critical => "red",
        _ => "white",
    };

    private static string Label(Severity s) => s switch
    {
        Severity.Good => "OK",
        Severity.Info => "INFO",
        Severity.Warning => "WARN",
        Severity.Critical => "CRITICAL",
        _ => "",
    };
}
