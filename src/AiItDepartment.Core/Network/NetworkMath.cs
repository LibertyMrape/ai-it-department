namespace AiItDepartment.Core.Network;

public static class NetworkMath
{
    /// <summary>Builds ping statistics; jitter is the mean absolute difference between consecutive samples (RFC 3550 style).</summary>
    public static PingStats Summarise(string host, int sent, IReadOnlyList<double> times, string? error = null)
    {
        ArgumentNullException.ThrowIfNull(times);
        if (times.Count == 0)
        {
            return new PingStats(host, sent, 0, null, null, null, null, error ?? "No replies");
        }

        double? jitter = null;
        if (times.Count > 1)
        {
            var diffs = times.Zip(times.Skip(1), (a, b) => Math.Abs(b - a));
            jitter = Math.Round(diffs.Average(), 1);
        }

        return new PingStats(host, sent, times.Count, Math.Round(times.Average(), 1), times.Min(), times.Max(), jitter, error);
    }
}
