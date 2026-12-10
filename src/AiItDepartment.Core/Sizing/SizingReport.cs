using System.Globalization;
using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Core.Sizing;

public static class SizingReport
{
    public static AgentReport Build(SizingResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var q = r.Input;
        var e = r.Estimate;
        var rec = r.Recommendation;
        var c = r.Currency;
        static string F(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);
        static string M(decimal d) => d.ToString("0.00", CultureInfo.InvariantCulture);

        var summary = rec.Primary is null
            ? "No connectivity plan could be recommended from the catalogue."
            : $"You need about {F(e.RequiredDownMbps)} Mbps down / {F(e.RequiredUpMbps)} Mbps up. " +
              $"Recommended: {rec.Primary.Name}" + (rec.Failover is null ? string.Empty : $" + {rec.Failover.Name} failover") +
              (rec.Cloud is null ? string.Empty : $" with {rec.Cloud.Name}") +
              $" for about {c} {M(rec.MonthlyTotal)}/month.";

        var sections = new List<ReportSection>
        {
            new()
            {
                Heading = "Your business",
                Facts =
                [
                    new("Staff", q.Staff.ToString(CultureInfo.InvariantCulture)),
                    new("Devices", q.Devices.ToString(CultureInfo.InvariantCulture)),
                    new("Video calls / day", q.VideoCallsPerDay.ToString(CultureInfo.InvariantCulture)),
                    new("Cloud apps", q.CloudApps.ToString(CultureInfo.InvariantCulture)),
                    new("POS terminals", q.PosTerminals.ToString(CultureInfo.InvariantCulture)),
                    new("CCTV cameras", $"{q.CctvCameras}{(q.CctvCloudRecording ? " (cloud recording)" : string.Empty)}"),
                    new("Backup / day", $"{F(q.BackupGbPerDay)} GB"),
                ],
            },
            new()
            {
                Heading = "Bandwidth calculation",
                Body = $"Required = Σ(components) × {F(e.Headroom)} headroom. Peak concurrent video calls: {e.PeakConcurrentCalls}. Estimated usage: ~{F(e.EstimatedMonthlyDataGb)} GB/month.",
                TableHeaders = ["Component", "Formula", "Down (Mbps)", "Up (Mbps)"],
                TableRows =
                [
                    .. e.Lines.Select(l => (IReadOnlyList<string>)[l.Component, l.Formula, F(Math.Round(l.DownMbps, 2)), F(Math.Round(l.UpMbps, 2))]),
                    ["Subtotal", "", F(e.SubtotalDownMbps), F(e.SubtotalUpMbps)],
                    ["Required", $"× {F(e.Headroom)}", F(e.RequiredDownMbps), F(e.RequiredUpMbps)],
                ],
            },
        };

        var recFacts = new List<KeyValuePair<string, string>>();
        if (rec.Primary is { } p)
        {
            recFacts.Add(new("Primary link", $"{p.Name} ({p.Technology}, {F(p.DownMbps)}/{F(p.UpMbps)} Mbps) — {c} {M(p.MonthlyPrice)}/mo"));
        }

        if (rec.Failover is { } fo)
        {
            recFacts.Add(new("Failover link", $"{fo.Name} ({fo.Technology}) — {c} {M(fo.MonthlyPrice)}/mo"));
        }

        if (rec.Cloud is { } cl)
        {
            recFacts.Add(new("Cloud bundle", $"{cl.Name} — {c} {M(rec.MonthlyCloudCost)}/mo"));
        }

        recFacts.Add(new("Estimated monthly total", $"{c} {M(rec.MonthlyTotal)}"));

        sections.Add(new ReportSection
        {
            Heading = "Recommendation",
            Facts = recFacts,
            Bullets = rec.Reasoning,
        });

        return new AgentReport { Title = "Connectivity & Cloud Sizing", Summary = summary, Kind = "sizing", Sections = sections };
    }
}
