using System.Globalization;
using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Core.Network;

public sealed record NetworkDiagnosis(NetworkMeasurements Measurements, IReadOnlyList<Finding> Findings, string Verdict);

/// <summary>Runs all network measurements in parallel and analyses them.</summary>
public sealed class NetworkDiagnosticsService(INetworkProbe probe, DiagnosticsOptions options)
{
    public DiagnosticsOptions Options { get; } = (options ?? throw new ArgumentNullException(nameof(options))).WithDefaults();

    public async Task<NetworkDiagnosis> RunAsync(CancellationToken ct = default)
    {
        var interfaces = probe.GetInterfaces();
        var gatewayHost = interfaces.FirstOrDefault(i => i.IsUp && i.Gateways.Count > 0)?.Gateways[0];

        var pingTasks = Options.PingHosts.Select(h => probe.PingAsync(h, Options.PingCount, Options.PingTimeoutMs, ct)).ToList();
        var gatewayTask = gatewayHost is null ? Task.FromResult<PingStats?>(null)
            : WrapAsync(probe.PingAsync(gatewayHost, Options.PingCount, Options.PingTimeoutMs, ct));
        var dnsTasks = Options.DnsHosts.Select(h => probe.ResolveAsync(h, ct)).ToList();

        await Task.WhenAll(pingTasks.Cast<Task>().Concat(dnsTasks).Append(gatewayTask)).ConfigureAwait(false);

        // Throughput runs after latency tests so it does not skew them.
        ThroughputResult? throughput = null;
        if (Options.RunThroughput && !string.IsNullOrWhiteSpace(Options.ThroughputUrl))
        {
            throughput = await probe.DownloadAsync(Options.ThroughputUrl, TimeSpan.FromSeconds(Options.ThroughputTimeoutSeconds), ct).ConfigureAwait(false);
        }

        var measurements = new NetworkMeasurements(
            [.. pingTasks.Select(t => t.Result)],
            await gatewayTask.ConfigureAwait(false),
            [.. dnsTasks.Select(t => t.Result)],
            throughput,
            interfaces);
        var findings = NetworkAnalyzer.Analyze(measurements, Options.ExpectedDownMbps);
        return new NetworkDiagnosis(measurements, findings, NetworkAnalyzer.Verdict(findings));
    }

    private static async Task<PingStats?> WrapAsync(Task<PingStats> t) => await t.ConfigureAwait(false);

    public static AgentReport BuildReport(NetworkDiagnosis d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var m = d.Measurements;
        static string F(double? v) => v is null ? "—" : v.Value.ToString("0.#", CultureInfo.InvariantCulture);
        var problems = d.Findings.Where(f => f.Severity >= Severity.Warning).ToList();
        var summary = $"Overall: {d.Verdict}. " + (problems.Count == 0
            ? "No problems detected."
            : $"{problems.Count} issue(s) found: {string.Join("; ", problems.Select(p => p.Title))}.");

        var sections = new List<ReportSection>();
        if (m.Primary is { } p)
        {
            sections.Add(new ReportSection
            {
                Heading = "Your connection",
                Facts =
                [
                    new("Adapter", $"{p.Name} ({p.Description})"),
                    new("Type", p.IsWireless ? "Wi-Fi" : p.Type),
                    new("Link speed", p.SpeedMbps > 0 ? $"{p.SpeedMbps} Mbps" : "unknown"),
                    new("IP address", string.Join(", ", p.Addresses)),
                    new("Router (gateway)", string.Join(", ", p.Gateways)),
                    new("DNS servers", p.DnsServers.Count > 0 ? string.Join(", ", p.DnsServers) : "—"),
                ],
            });
        }

        var pingRows = new List<IReadOnlyList<string>>();
        if (m.Gateway is { } g)
        {
            pingRows.Add([$"{g.Host} (router)", F(g.AvgMs), F(g.JitterMs), $"{F(g.LossPercent)}%"]);
        }

        pingRows.AddRange(m.Pings.Select(x => (IReadOnlyList<string>)[x.Host, F(x.AvgMs), F(x.JitterMs), $"{F(x.LossPercent)}%"]));
        sections.Add(new ReportSection { Heading = "Latency & packet loss", TableHeaders = ["Host", "Avg ms", "Jitter ms", "Loss"], TableRows = pingRows });
        sections.Add(new ReportSection
        {
            Heading = "DNS resolution",
            TableHeaders = ["Name", "Time ms", "Result"],
            TableRows = [.. m.Dns.Select(x => (IReadOnlyList<string>)[x.Host, F(x.ElapsedMs), x.Success ? string.Join(", ", x.Addresses.Take(2)) : $"FAILED: {x.Error}"])],
        });
        if (m.Throughput is { } t)
        {
            sections.Add(new ReportSection
            {
                Heading = "Download throughput",
                Facts =
                [
                    new("Test URL", t.Url),
                    new("Result", t.Success ? $"{F(t.Mbps)} Mbps ({t.Bytes / 1_000_000.0:0.0} MB in {t.Seconds:0.0}s)" : $"Failed: {t.Error}"),
                ],
            });
        }

        sections.Add(new ReportSection { Heading = "Diagnosis", Findings = d.Findings });
        return new AgentReport { Title = "Network Diagnosis", Summary = summary, Kind = "network", Sections = sections };
    }
}
