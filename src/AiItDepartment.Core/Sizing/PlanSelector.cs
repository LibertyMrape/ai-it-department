using System.Globalization;

namespace AiItDepartment.Core.Sizing;

/// <summary>Chooses the cheapest plan that satisfies the estimate, plus failover and cloud bundle.</summary>
public sealed class PlanSelector(PlanCatalogue catalogue)
{
    public PlanCatalogue Catalogue { get; } = catalogue ?? throw new ArgumentNullException(nameof(catalogue));

    public SizingResult Size(SizingQuestionnaire q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var errors = q.Validate().ToList();
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", errors), nameof(q));
        }

        var estimate = BandwidthCalculator.Estimate(q);
        return new SizingResult(q, estimate, Recommend(q, estimate), Catalogue.Currency);
    }

    public PlanRecommendation Recommend(SizingQuestionnaire q, BandwidthEstimate e)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(e);
        var reasons = new List<string>();
        var c = Catalogue.Currency;
        static string M(decimal d) => d.ToString("0.00", CultureInfo.InvariantCulture);

        var allowed = Catalogue.Connectivity
            .Where(p => q.AvailableTechnologies.Count == 0
                        || q.AvailableTechnologies.Any(t => string.Equals(t, p.Technology, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.MonthlyPrice)
            .ThenByDescending(p => p.DownMbps)
            .ToList();

        if (allowed.Count == 0)
        {
            reasons.Add("No plans match the technologies available at your premises; showing the full catalogue instead.");
            allowed = [.. Catalogue.Connectivity.OrderBy(p => p.MonthlyPrice)];
        }

        var rejected = new List<ConnectivityPlan>();
        ConnectivityPlan? primary = null;
        foreach (var plan in allowed)
        {
            if (Fits(plan, e, out _))
            {
                primary = plan;
                break;
            }

            rejected.Add(plan);
        }

        if (primary is null)
        {
            primary = allowed.OrderByDescending(p => p.DownMbps).ThenByDescending(p => p.UpMbps).First();
            reasons.Add($"No single plan meets {e.RequiredDownMbps} Mbps down / {e.RequiredUpMbps} Mbps up. Recommending the largest ({primary.Name}) — consider two bonded links or reducing CCTV cloud uploads.");
        }
        else
        {
            reasons.Add($"{primary.Name} is the cheapest plan that covers {e.RequiredDownMbps} Mbps down / {e.RequiredUpMbps} Mbps up (incl. {(e.Headroom - 1) * 100:0}% headroom) at {c} {M(primary.MonthlyPrice)}/month.");
            foreach (var r in rejected.Take(3))
            {
                Fits(r, e, out var why);
                reasons.Add($"Skipped {r.Name} ({c} {M(r.MonthlyPrice)}): {why}.");
            }
        }

        if (e.PeakConcurrentCalls > 0 && primary.TypicalLatencyMs > 30)
        {
            reasons.Add($"{primary.Technology} latency (~{primary.TypicalLatencyMs} ms) is acceptable but video calls will feel better on fibre if it becomes available.");
        }

        // Failover: businesses taking card payments or with >10 staff should not go down with one link.
        ConnectivityPlan? failover = null;
        if (q.PosTerminals > 0 || q.Staff > 10)
        {
            failover = Catalogue.Connectivity
                .Where(p => !string.Equals(p.Technology, primary.Technology, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.MonthlyPrice)
                .FirstOrDefault();
            if (failover is not null)
            {
                reasons.Add(q.PosTerminals > 0
                    ? $"Added {failover.Name} as failover so card payments keep working if the main line drops."
                    : $"Added {failover.Name} as failover — with {q.Staff} staff an outage costs more than the backup line.");
            }
        }

        // Cloud bundle: must hold every user and the backup volume (30 days of daily changes is a sensible minimum).
        var backupNeedGb = q.BackupGbPerDay * 30;
        var cloud = Catalogue.CloudBundles
            .Where(b => b.MaxUsers >= q.Staff && b.BackupGb >= backupNeedGb)
            .OrderBy(b => b.BasePrice + (b.PricePerUser * q.Staff))
            .FirstOrDefault()
            ?? Catalogue.CloudBundles.OrderByDescending(b => b.MaxUsers).ThenByDescending(b => b.BackupGb).FirstOrDefault();

        var cloudCost = cloud is null ? 0m : cloud.BasePrice + (cloud.PricePerUser * q.Staff);
        if (cloud is not null)
        {
            reasons.Add($"{cloud.Name}: {q.Staff} users × {c} {M(cloud.PricePerUser)} + {c} {M(cloud.BasePrice)} base = {c} {M(cloudCost)}/month; includes {cloud.BackupGb} GB backup (you need ~{backupNeedGb:0} GB for 30 days of changes)"
                        + (cloud.IncludesDeviceManagement ? " and device management." : "."));
        }

        var conn = primary.MonthlyPrice + (failover?.MonthlyPrice ?? 0);
        return new PlanRecommendation(primary, failover, cloud, conn, cloudCost, conn + cloudCost, reasons, rejected);
    }

    internal static bool Fits(ConnectivityPlan p, BandwidthEstimate e, out string why)
    {
        if (p.DownMbps < e.RequiredDownMbps)
        {
            why = $"{p.DownMbps} Mbps down < {e.RequiredDownMbps} needed";
            return false;
        }

        if (p.UpMbps < e.RequiredUpMbps)
        {
            why = $"{p.UpMbps} Mbps up < {e.RequiredUpMbps} needed";
            return false;
        }

        if (p.DataCapGb is { } cap && cap < e.EstimatedMonthlyDataGb)
        {
            why = $"{cap} GB data cap < ~{e.EstimatedMonthlyDataGb} GB/month estimated";
            return false;
        }

        why = "fits";
        return true;
    }
}
