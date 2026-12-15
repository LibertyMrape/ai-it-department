using System.Globalization;
using System.Text.Json;
using AiItDepartment.Core.Compliance;
using AiItDepartment.Core.Reporting;
using AiItDepartment.Core.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AiItDepartment.Api.Platform;

public static class ComplianceFrameworks
{
    public const string Security = "security";
    public const string DataProtection = "data-protection";

    public static IReadOnlyList<ChecklistItem>? Items(string framework) => framework switch
    {
        Security => SecurityChecklist.Items,
        DataProtection => DataProtectionChecklist.Items,
        _ => null,
    };

    public static Dictionary<string, bool> Answers(ComplianceState? state)
    {
        if (state is null) return [];
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, bool>>(state.AnswersJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// The quarterly IT and data protection report a practice owner can hand to their partners or an auditor:
/// what was checked, what went wrong, what was fixed, and what to do next.
/// </summary>
public sealed class QuarterlyReportService(AppDbContext db, IOptions<MonitoringOptions> options, TimeProvider clock)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static (DateTime Start, DateTime End, string Label) QuarterOf(DateTime utc)
    {
        var q = ((utc.Month - 1) / 3) + 1;
        var start = new DateTime(utc.Year, ((q - 1) * 3) + 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return (start, start.AddMonths(3), $"Q{q} {utc.Year}");
    }

    public async Task<AgentReport> BuildAsync(Guid orgId, int? year = null, int? quarter = null, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var (start, end, label) = year is { } y && quarter is { } q and >= 1 and <= 4
            ? QuarterOf(new DateTime(y, ((q - 1) * 3) + 1, 1, 0, 0, 0, DateTimeKind.Utc))
            : QuarterOf(now);
        var until = end < now ? end : now;

        var org = await db.Organisations.AsNoTracking().FirstAsync(o => o.Id == orgId, ct).ConfigureAwait(false);
        var sites = await db.Sites.AsNoTracking().Where(s => s.OrganisationId == orgId).ToListAsync(ct).ConfigureAwait(false);
        var offices = await db.Offices.AsNoTracking().Where(o => o.OrganisationId == orgId && o.RevokedAt == null).ToListAsync(ct).ConfigureAwait(false);
        var runs = await db.CheckRuns.AsNoTracking().Where(r => r.OrganisationId == orgId && r.CreatedAt >= start && r.CreatedAt < end)
            .Select(r => new { r.Kind, r.SiteId, r.OfficeId, r.Score, r.Grade, r.Verdict, r.DownloadMbps, r.CreatedAt }).ToListAsync(ct).ConfigureAwait(false);
        var alerts = await db.Alerts.AsNoTracking().Where(a => a.OrganisationId == orgId && a.CreatedAt >= start && a.CreatedAt < end).ToListAsync(ct).ConfigureAwait(false);
        var openAlerts = await db.Alerts.AsNoTracking().Where(a => a.OrganisationId == orgId && a.ResolvedAt == null).ToListAsync(ct).ConfigureAwait(false);
        var fixes = await db.FixJobs.AsNoTracking().Where(f => f.OrganisationId == orgId && f.CreatedAt >= start && f.CreatedAt < end).ToListAsync(ct).ConfigureAwait(false);
        var help = await db.HelpRequests.AsNoTracking().Where(h => h.OrganisationId == orgId && h.CreatedAt >= start && h.CreatedAt < end)
            .Select(h => new { h.Topic, h.Suspicious }).ToListAsync(ct).ConfigureAwait(false);
        var compliance = await db.Compliance.AsNoTracking().Where(c => c.OrganisationId == orgId).ToListAsync(ct).ConfigureAwait(false);

        var sections = new List<ReportSection>();
        var actions = new List<string>();

        // Websites
        var siteRows = sites.Select(s =>
        {
            var r = runs.Where(x => x.SiteId == s.Id && x.Score is not null).ToList();
            var avg = r.Count > 0 ? r.Average(x => x.Score!.Value).ToString("0", Inv) + "%" : "-";
            return (IReadOnlyList<string>)[s.Domain, r.Count.ToString(Inv), avg, s.LastGrade ?? "-"];
        }).ToList();
        sections.Add(new ReportSection
        {
            Heading = "Websites checked",
            Body = sites.Count == 0 ? "No websites are being monitored yet." : "Each website is checked automatically for HTTPS, security headers, email spoofing protection and exposed services.",
            TableHeaders = sites.Count == 0 ? null : ["Website", "Checks", "Average score", "Latest grade"],
            TableRows = siteRows,
        });
        foreach (var s in sites.Where(s => s.LastGrade is "D" or "F"))
        {
            actions.Add($"Fix the weak points on {s.Domain} (latest grade {s.LastGrade}). The latest website report lists the steps.");
        }

        // Offices
        var expectedPerOffice = Math.Max(1.0, (until - start).TotalSeconds / Math.Max(60, options.Value.AgentIntervalSeconds));
        var officeRows = offices.Select(o =>
        {
            var r = runs.Where(x => x.OfficeId == o.Id).ToList();
            var coverage = Math.Min(100, r.Count / expectedPerOffice * 100);
            var healthy = r.Count == 0 ? 0 : r.Count(x => x.Verdict == "Healthy") * 100.0 / r.Count;
            var speed = r.Where(x => x.DownloadMbps is not null).Select(x => x.DownloadMbps!.Value).DefaultIfEmpty().Average();
            return (IReadOnlyList<string>)[o.Name, coverage.ToString("0", Inv) + "%", r.Count == 0 ? "-" : healthy.ToString("0", Inv) + "%", speed > 0 ? speed.ToString("0.0", Inv) + " Mbps" : "-"];
        }).ToList();
        sections.Add(new ReportSection
        {
            Heading = "Office network",
            Body = offices.Count == 0 ? "No office agent is installed yet, so the office network was not monitored." : "Monitored = share of expected check-ins received from the office agent. Healthy = share of check-ins with no network problem.",
            TableHeaders = offices.Count == 0 ? null : ["Office", "Monitored", "Healthy", "Average download"],
            TableRows = officeRows,
        });
        if (offices.Count == 0) actions.Add("Install the office agent so the network is checked every 15 minutes.");

        // Alerts
        sections.Add(new ReportSection
        {
            Heading = "Alerts",
            Facts =
            [
                new("Raised this quarter", alerts.Count.ToString(Inv)),
                new("Critical", alerts.Count(a => a.Severity == AlertSeverity.Critical).ToString(Inv)),
                new("Resolved", alerts.Count(a => a.ResolvedAt is not null).ToString(Inv)),
                new("Still open now", openAlerts.Count.ToString(Inv)),
            ],
            Bullets = openAlerts.OrderByDescending(a => a.Severity).Take(8).Select(a => $"{a.Severity}: {a.Title}").ToList(),
        });
        if (openAlerts.Any(a => a.Severity == AlertSeverity.Critical)) actions.Add("Deal with the open critical alerts listed above first.");

        // Fixes and help desk
        sections.Add(new ReportSection
        {
            Heading = "Fixes and staff requests",
            Facts =
            [
                new("Fixes requested", fixes.Count.ToString(Inv)),
                new("Fixes completed", fixes.Count(f => f.Status == FixJobStatus.Succeeded).ToString(Inv)),
                new("Fixes rejected or expired", fixes.Count(f => f.Status is FixJobStatus.Rejected or FixJobStatus.Expired).ToString(Inv)),
                new("Staff questions", help.Count.ToString(Inv)),
                new("Flagged as suspicious", help.Count(h => h.Suspicious).ToString(Inv)),
            ],
            TableHeaders = fixes.Count == 0 ? null : ["Fix", "Count", "Succeeded"],
            TableRows = fixes.GroupBy(f => f.FixId).Select(g => (IReadOnlyList<string>)[FixService.Title(g.Key), g.Count().ToString(Inv), g.Count(f => f.Status == FixJobStatus.Succeeded).ToString(Inv)]).ToList(),
        });
        var topTopic = help.GroupBy(h => h.Topic).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (topTopic is not null && topTopic.Count() >= 5)
        {
            actions.Add($"'{HelpTopics.Find(topTopic.Key).Name}' came up {topTopic.Count()} times. A short staff briefing or a permanent fix would save time.");
        }

        // Compliance
        var facts = new List<KeyValuePair<string, string>>();
        foreach (var fw in new[] { ComplianceFrameworks.Security, ComplianceFrameworks.DataProtection })
        {
            var state = compliance.FirstOrDefault(c => c.Framework == fw);
            var name = fw == ComplianceFrameworks.Security ? "Security checklist" : "Data protection readiness";
            if (state is null)
            {
                facts.Add(new(name, "Not filled in"));
                actions.Add($"Fill in the {name.ToLowerInvariant()} in the portal.");
                continue;
            }

            var result = ChecklistScoring.Score(ComplianceFrameworks.Items(fw)!, ComplianceFrameworks.Answers(state));
            facts.Add(new(name, $"{result.Percent.ToString("0", Inv)}% (grade {result.Grade})"));
            actions.AddRange(result.Missing.OrderByDescending(m => m.Weight).Take(2).Select(m => m.Fix));
        }

        sections.Add(new ReportSection { Heading = "Security and data protection", Facts = facts, Body = DataProtectionChecklist.Disclaimer });
        sections.Add(new ReportSection
        {
            Heading = "Recommended next steps",
            Bullets = actions.Count == 0 ? ["Keep going: no urgent actions this quarter."] : actions.Distinct().Take(8).ToList(),
        });

        var summary = $"{org.Name}, {label}: {runs.Count} automatic checks, {alerts.Count} alerts ({openAlerts.Count} still open), {fixes.Count(f => f.Status == FixJobStatus.Succeeded)} fixes completed.";
        return new AgentReport
        {
            Title = $"Quarterly IT and Data Protection Report, {label}",
            Summary = summary,
            Kind = "quarterly",
            GeneratedAt = clock.GetUtcNow(),
            Sections = sections,
        };
    }
}
