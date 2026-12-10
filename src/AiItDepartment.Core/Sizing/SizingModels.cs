namespace AiItDepartment.Core.Sizing;

/// <summary>Answers to the connectivity &amp; cloud sizing questionnaire.</summary>
public sealed record SizingQuestionnaire
{
    public int Staff { get; init; } = 5;
    /// <summary>Total devices (laptops, phones, tablets, printers...). Devices beyond one-per-staff add load.</summary>
    public int Devices { get; init; } = 8;
    public int VideoCallsPerDay { get; init; } = 4;
    /// <summary>Number of cloud/SaaS apps in daily use (email, accounting, CRM, file sync...).</summary>
    public int CloudApps { get; init; } = 3;
    public int PosTerminals { get; init; }
    public int CctvCameras { get; init; }
    /// <summary>If true, cameras stream continuously to the cloud; otherwise only remote viewing is assumed.</summary>
    public bool CctvCloudRecording { get; init; }
    /// <summary>Data changed per day that must be backed up off-site, in GB.</summary>
    public double BackupGbPerDay { get; init; }
    /// <summary>Optional: technologies available at the premises (e.g. "Fibre", "LTE"). Empty = all.</summary>
    public IReadOnlyList<string> AvailableTechnologies { get; init; } = [];

    public IEnumerable<string> Validate()
    {
        if (Staff is < 1 or > 1000) yield return "Staff must be between 1 and 1000.";
        if (Devices < 0) yield return "Devices cannot be negative.";
        if (VideoCallsPerDay < 0) yield return "Video calls per day cannot be negative.";
        if (CloudApps < 0) yield return "Cloud apps cannot be negative.";
        if (PosTerminals < 0) yield return "POS terminals cannot be negative.";
        if (CctvCameras < 0) yield return "CCTV cameras cannot be negative.";
        if (BackupGbPerDay < 0) yield return "Backup GB per day cannot be negative.";
    }
}

/// <summary>One line of the bandwidth calculation so the maths is fully transparent.</summary>
public sealed record BandwidthLine(string Component, string Formula, double DownMbps, double UpMbps);

public sealed record BandwidthEstimate(
    IReadOnlyList<BandwidthLine> Lines,
    double SubtotalDownMbps,
    double SubtotalUpMbps,
    double Headroom,
    double RequiredDownMbps,
    double RequiredUpMbps,
    double EstimatedMonthlyDataGb,
    int PeakConcurrentCalls);

public sealed record PlanRecommendation(
    ConnectivityPlan? Primary,
    ConnectivityPlan? Failover,
    CloudBundle? Cloud,
    decimal MonthlyConnectivityCost,
    decimal MonthlyCloudCost,
    decimal MonthlyTotal,
    IReadOnlyList<string> Reasoning,
    IReadOnlyList<ConnectivityPlan> RejectedCheaperPlans);

public sealed record SizingResult(SizingQuestionnaire Input, BandwidthEstimate Estimate, PlanRecommendation Recommendation, string Currency);
