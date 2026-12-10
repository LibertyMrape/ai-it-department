using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Tests;

public class ReportRendererTests
{
    private static AgentReport Sample() => new()
    {
        Title = "Test <Report>",
        Summary = "Summary with <b>html</b>",
        Kind = "test",
        GeneratedAt = new DateTimeOffset(2026, 12, 10, 8, 30, 0, TimeSpan.Zero),
        Sections =
        [
            new ReportSection
            {
                Heading = "Facts",
                Facts = [new("Pipe | value", "a|b")],
                Bullets = ["first reason"],
            },
            new ReportSection
            {
                Heading = "Table",
                TableHeaders = ["Host", "ms"],
                TableRows = [["1.1.1.1", "12"]],
                Findings =
                [
                    new Finding(Severity.Critical, "Bad <thing>", "Detail <script>alert(1)</script>", ["Step one", "Step two"]),
                    Finding.Ok("Good thing", "fine"),
                ],
            },
        ],
    };

    [Fact]
    public void Markdown_HasStructureAndEscapesPipes()
    {
        var md = ReportRenderer.ToMarkdown(Sample());

        Assert.StartsWith("# Test <Report>", md, StringComparison.Ordinal);
        Assert.Contains("_Generated 2026-12-10 08:30 UTC", md, StringComparison.Ordinal);
        Assert.Contains("| Pipe \\| value | a\\|b |", md, StringComparison.Ordinal);
        Assert.Contains("| Host | ms |", md, StringComparison.Ordinal);
        Assert.Contains("|---|---|", md, StringComparison.Ordinal);
        Assert.Contains("- first reason", md, StringComparison.Ordinal);
        Assert.Contains("### 🛑 Bad <thing>", md, StringComparison.Ordinal);
        Assert.Contains("1. Step one\n2. Step two", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_IsStandaloneAndEncodesUserContent()
    {
        var html = ReportRenderer.ToHtml(Sample());

        Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.Ordinal);
        Assert.Contains("<title>Test &lt;Report&gt;</title>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("class=\"finding Critical\"", html, StringComparison.Ordinal);
        Assert.Contains("<li>Step two</li>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void WorstSeverity_IsMaxAcrossSections() => Assert.Equal(Severity.Critical, Sample().WorstSeverity);

    [Theory]
    [InlineData(ReportFormat.Markdown, "# ")]
    [InlineData(ReportFormat.Html, "<!DOCTYPE html>")]
    public void Render_Dispatches(ReportFormat format, string prefix) =>
        Assert.StartsWith(prefix, ReportRenderer.Render(Sample(), format), StringComparison.Ordinal);
}
