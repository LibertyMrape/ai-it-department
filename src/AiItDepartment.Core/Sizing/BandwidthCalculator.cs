using System.Globalization;

namespace AiItDepartment.Core.Sizing;

/// <summary>
/// Transparent bandwidth model. Every constant is public so the README, UI and tests share one source of truth.
/// </summary>
public static class BandwidthCalculator
{
    public const double GeneralDownPerUserMbps = 1.5;   // browsing, email, SaaS UIs
    public const double GeneralUpPerUserMbps = 0.5;
    public const double ExtraDeviceDownMbps = 0.5;      // phones/tablets/printers beyond one per staff
    public const double ExtraDeviceUpMbps = 0.1;
    public const double ConcurrencyFactor = 0.6;        // not everyone is busy at the same moment
    public const double VideoCallMbps = 3.0;            // HD call, symmetric
    public const double CallDurationMinutes = 45;
    public const double WorkdayMinutes = 480;
    public const double CallPeakFactor = 2.0;           // calls cluster in the morning
    public const double CloudAppPerUserMbps = 0.25;     // sync / API chatter per app per user
    public const double PosTerminalMbps = 0.1;          // card authorisations are tiny but must never fail
    public const double CctvCloudUpPerCameraMbps = 2.0; // 1080p H.264 continuous upload
    public const double CctvRemoteViewUpPerCameraMbps = 0.5;
    public const double BackupWindowHours = 8;          // overnight window
    public const double Headroom = 1.3;                 // 30% growth/burst headroom
    public const int WorkingDaysPerMonth = 22;
    public const double GeneralGbPerUserPerDay = 2.0;
    public const double VideoCallGbPerHour = 1.35;      // 3 Mbps ≈ 1.35 GB/h down

    public static int PeakConcurrentCalls(int staff, int callsPerDay)
    {
        if (callsPerDay <= 0) return 0;
        var raw = Math.Ceiling(callsPerDay * (CallDurationMinutes / WorkdayMinutes) * CallPeakFactor);
        return (int)Math.Clamp(raw, 1, Math.Max(1, staff));
    }

    /// <summary>Backup upload rate in Mbps: GB × 8 000 Mb/GB ÷ (window hours × 3600 s).</summary>
    public static double BackupUploadMbps(double gbPerDay) => gbPerDay * 8000 / (BackupWindowHours * 3600);

    public static BandwidthEstimate Estimate(SizingQuestionnaire q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var lines = new List<BandwidthLine>();
        static string F(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);

        lines.Add(new("General use", $"{q.Staff} staff × {F(GeneralDownPerUserMbps)}/{F(GeneralUpPerUserMbps)} Mbps × {F(ConcurrencyFactor)} concurrency",
            q.Staff * GeneralDownPerUserMbps * ConcurrencyFactor,
            q.Staff * GeneralUpPerUserMbps * ConcurrencyFactor));

        var extraDevices = Math.Max(0, q.Devices - q.Staff);
        if (extraDevices > 0)
        {
            lines.Add(new("Extra devices", $"{extraDevices} devices × {F(ExtraDeviceDownMbps)}/{F(ExtraDeviceUpMbps)} Mbps × {F(ConcurrencyFactor)}",
                extraDevices * ExtraDeviceDownMbps * ConcurrencyFactor,
                extraDevices * ExtraDeviceUpMbps * ConcurrencyFactor));
        }

        var calls = PeakConcurrentCalls(q.Staff, q.VideoCallsPerDay);
        if (calls > 0)
        {
            lines.Add(new("Video calls", $"{calls} peak concurrent call(s) × {F(VideoCallMbps)} Mbps symmetric (ceil({q.VideoCallsPerDay} × {F(CallDurationMinutes)}/{F(WorkdayMinutes)} × {F(CallPeakFactor)}))",
                calls * VideoCallMbps, calls * VideoCallMbps));
        }

        if (q.CloudApps > 0)
        {
            var v = q.Staff * q.CloudApps * CloudAppPerUserMbps;
            lines.Add(new("Cloud apps", $"{q.Staff} staff × {q.CloudApps} apps × {F(CloudAppPerUserMbps)} Mbps", v, v / 2));
        }

        if (q.PosTerminals > 0)
        {
            var v = q.PosTerminals * PosTerminalMbps;
            lines.Add(new("POS terminals", $"{q.PosTerminals} × {F(PosTerminalMbps)} Mbps", v, v));
        }

        if (q.CctvCameras > 0)
        {
            var perCam = q.CctvCloudRecording ? CctvCloudUpPerCameraMbps : CctvRemoteViewUpPerCameraMbps;
            lines.Add(new("CCTV", $"{q.CctvCameras} cameras × {F(perCam)} Mbps up ({(q.CctvCloudRecording ? "cloud recording" : "remote viewing")})",
                0, q.CctvCameras * perCam));
        }

        if (q.BackupGbPerDay > 0)
        {
            lines.Add(new("Off-site backup", $"{F(q.BackupGbPerDay)} GB × 8000 ÷ ({F(BackupWindowHours)} h × 3600 s)",
                0, BackupUploadMbps(q.BackupGbPerDay)));
        }

        var down = lines.Sum(l => l.DownMbps);
        var up = lines.Sum(l => l.UpMbps);

        var monthlyGb = WorkingDaysPerMonth * (
            q.Staff * GeneralGbPerUserPerDay
            + q.VideoCallsPerDay * (CallDurationMinutes / 60) * VideoCallGbPerHour
            + q.BackupGbPerDay)
            + (q.CctvCloudRecording ? q.CctvCameras * CctvCloudUpPerCameraMbps * 3600 * 24 * 30 / 8000 : 0);

        return new BandwidthEstimate(
            lines,
            Round(down),
            Round(up),
            Headroom,
            Round(down * Headroom),
            Round(up * Headroom),
            Math.Round(monthlyGb, 0),
            calls);
    }

    private static double Round(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);
}
