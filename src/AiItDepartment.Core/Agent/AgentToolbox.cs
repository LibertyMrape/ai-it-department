using AiItDepartment.Core;
using System.Globalization;
using System.Text;
using AiItDepartment.Core.Network;
using AiItDepartment.Core.Reporting;
using AiItDepartment.Core.Security;
using AiItDepartment.Core.Sizing;

namespace AiItDepartment.Core.Agent;

public sealed record ToolResult(string Tool, string ChatText, AgentReport? Report, object? Data = null);

/// <summary>The agent's real tools. Both the rule-based planner and the LLM call these same methods.</summary>
public sealed class AgentToolbox(
    Func<DiagnosticsOptions, NetworkDiagnosticsService> networkFactory,
    DiagnosticsOptions diagnosticsDefaults,
    SecurityScanService security,
    PlanSelector plans)
{
    public const string NetworkTool = "run_network_diagnostics";
    public const string SizingTool = "size_connectivity_and_cloud";
    public const string SecurityTool = "check_domain_security";
    public const string ChecklistTool = "score_security_checklist";
    public const string PlansTool = "list_plans";

    public PlanSelector Plans { get; } = plans;

    public async Task<ToolResult> RunNetworkAsync(double? expectedDownMbps, CancellationToken ct = default)
    {
        var opts = new DiagnosticsOptions
        {
            PingHosts = [.. diagnosticsDefaults.PingHosts],
            DnsHosts = [.. diagnosticsDefaults.DnsHosts],
            ThroughputUrl = diagnosticsDefaults.ThroughputUrl,
            PingCount = diagnosticsDefaults.PingCount,
            PingTimeoutMs = diagnosticsDefaults.PingTimeoutMs,
            ThroughputTimeoutSeconds = diagnosticsDefaults.ThroughputTimeoutSeconds,
            RunThroughput = diagnosticsDefaults.RunThroughput,
            ExpectedDownMbps = expectedDownMbps ?? diagnosticsDefaults.ExpectedDownMbps,
        };
        var diagnosis = await networkFactory(opts).RunAsync(ct).ConfigureAwait(false);
        var report = NetworkDiagnosticsService.BuildReport(diagnosis);
        var m = diagnosis.Measurements;
        var sb = new StringBuilder(ChatFormatter.FromReport(report, "🩺"));
        sb.Append("\n\n| Measurement | Result |\n|---|---|\n");
        if (m.Primary is { } nic)
        {
            sb.Append(CultureInfo.InvariantCulture, $"| Connection | {(nic.IsWireless ? "Wi-Fi" : nic.Type)} ({nic.Name}) |\n");
        }

        if (m.Gateway is { } gw)
        {
            sb.Append(CultureInfo.InvariantCulture, $"| Router {gw.Host} | {gw.AvgMs?.ToString("0.#", CultureInfo.InvariantCulture) ?? "—"} ms, {gw.LossPercent:0.#}% loss |\n");
        }

        foreach (var p in m.Pings)
        {
            sb.Append(CultureInfo.InvariantCulture, $"| Ping {p.Host} | {p.AvgMs?.ToString("0.#", CultureInfo.InvariantCulture) ?? "—"} ms, jitter {p.JitterMs?.ToString("0.#", CultureInfo.InvariantCulture) ?? "—"} ms, {p.LossPercent:0.#}% loss |\n");
        }

        var dnsOk = m.Dns.Where(d => d.Success).ToList();
        sb.Append(CultureInfo.InvariantCulture, $"| DNS lookup (avg) | {(dnsOk.Count == 0 ? "failed" : $"{dnsOk.Average(d => d.ElapsedMs):0} ms")} |\n");
        if (m.Throughput is { } t)
        {
            sb.Append(CultureInfo.InvariantCulture, $"| Download speed | {(t.Success ? $"{t.Mbps:0.#} Mbps" : "test failed")} |\n");
        }

        return new ToolResult(NetworkTool, sb.ToString().ReplaceLineEndings("\n").TrimEnd(), report, diagnosis);
    }

    public ToolResult Size(SizingQuestionnaire q, IReadOnlyCollection<string>? assumed = null)
    {
        var result = Plans.Size(q);
        var report = SizingReport.Build(result);
        var text = ChatFormatter.FromReport(report, "📶", maxFindings: 0);
        var sb = new StringBuilder(text);
        var e = result.Estimate;
        sb.Append("\n\n| Component | Down Mbps | Up Mbps |\n|---|---|---|\n");
        foreach (var l in e.Lines)
        {
            sb.Append(CultureInfo.InvariantCulture, $"| {l.Component} | {l.DownMbps:0.#} | {l.UpMbps:0.#} |\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"| **Required (× {e.Headroom:0.0} headroom)** | **{e.RequiredDownMbps:0.#}** | **{e.RequiredUpMbps:0.#}** |\n");
        sb.Append("\n**Why this plan:**\n");
        var reasons = result.Recommendation.Reasoning;
        foreach (var r in reasons.Where(x => !x.StartsWith("Skipped", StringComparison.Ordinal))
                     .Concat(reasons.Where(x => x.StartsWith("Skipped", StringComparison.Ordinal)).Take(2)))
        {
            sb.Append("- ").Append(r).Append('\n');
        }

        if (assumed is { Count: > 0 })
        {
            sb.AppendLine().Append("_Assumed defaults for: ").Append(string.Join(", ", assumed))
              .AppendLine(". Tell me the real numbers (e.g. \"12 staff, 4 cameras, 20 GB backup\") or use the sizing form for a precise answer._");
        }

        return new ToolResult(SizingTool, sb.ToString().ReplaceLineEndings("\n").TrimEnd(), report, result);
    }

    public async Task<ToolResult> CheckSecurityAsync(string domain, bool scanPorts, bool ownershipConfirmed, CancellationToken ct = default)
    {
        try
        {
            return await CheckSecurityCoreAsync(domain, scanPorts, ownershipConfirmed, ct).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return new ToolResult(SecurityTool, $"🔐 **{domain}**\n\n{ex.UserMessage()}", null);
        }
    }

    private async Task<ToolResult> CheckSecurityCoreAsync(string domain, bool scanPorts, bool ownershipConfirmed, CancellationToken ct)
    {
        if (scanPorts && !ownershipConfirmed)
        {
            var warn = $"⚠️ {SecurityScanService.ConsentWarning}\n\nI'll run the passive checks (HTTPS, headers, SPF/DMARC) now. " +
                       "To include ports, say e.g. \"scan ports on example.com — I own this server\" or tick the ownership box.";
            var passive = await security.ScanAsync(domain, new SecurityScanOptions(), ct).ConfigureAwait(false);
            return new ToolResult(SecurityTool, warn + "\n\n" + SecurityChat(passive.Report), passive.Report, passive);
        }

        var result = await security.ScanAsync(domain, new SecurityScanOptions { ScanPorts = scanPorts, OwnershipConfirmed = ownershipConfirmed }, ct).ConfigureAwait(false);
        return new ToolResult(SecurityTool, SecurityChat(result.Report), result.Report, result);
    }

    private static string SecurityChat(AgentReport report) =>
        ChatFormatter.FromReport(report, "🔐", maxFindings: 4, factsSection: "Score", minSeverity: Severity.Info);

    public static ToolResult Checklist(IReadOnlyDictionary<string, bool>? answers)
    {
        if (answers is null || answers.Count == 0)
        {
            var sb = new StringBuilder("🛡️ **Small-business security checklist** — answer yes/no to each (or open the Checklist panel):\n\n");
            foreach (var i in SecurityChecklist.Items)
            {
                sb.Append("- **").Append(i.Question).Append("** (").Append(i.Weight).AppendLine(" pts)");
            }

            sb.AppendLine().Append("Example: _\"we have MFA, automatic updates and antivirus but no backups\"_");
            return new ToolResult(ChecklistTool, sb.ToString().ReplaceLineEndings("\n"), null, SecurityChecklist.Items);
        }

        var result = SecurityChecklist.Score(answers);
        var report = result.ToReport();
        return new ToolResult(ChecklistTool, ChatFormatter.FromReport(report, "🛡️", maxFindings: 3), report, result);
    }

    public ToolResult ListPlans()
    {
        var c = Plans.Catalogue;
        var sb = new StringBuilder("📋 **Plans catalogue** (").Append(c.Currency).AppendLine("/month)\n");
        sb.AppendLine("| Plan | Tech | Down/Up Mbps | Price |").AppendLine("|---|---|---|---|");
        foreach (var p in c.Connectivity.OrderBy(p => p.MonthlyPrice))
        {
            sb.Append(CultureInfo.InvariantCulture, $"| {p.Name} | {p.Technology} | {p.DownMbps}/{p.UpMbps} | {p.MonthlyPrice:0} |").AppendLine();
        }

        sb.AppendLine().AppendLine("**Cloud bundles**");
        foreach (var b in c.CloudBundles)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- {b.Name}: {b.PricePerUser:0.##}/user + {b.BasePrice:0} base, {b.StorageGbPerUser} GB/user, {b.BackupGb} GB backup (≤{b.MaxUsers} users)").AppendLine();
        }

        return new ToolResult(PlansTool, sb.ToString().ReplaceLineEndings("\n").TrimEnd(), null, c);
    }

    public static string HelpText =>
        $"""
        👋 I'm your **{Brand.Name}** — the IT person your business doesn't have. I can:

        - 🩺 **Diagnose slow internet** — real ping, packet loss, DNS timing and a download speed test, with fix steps. _Try: "Why is our internet so slow?"_
        - 📶 **Size your connectivity & cloud** — bandwidth maths + the cheapest plan that fits. _Try: "What internet do we need for 15 staff, 6 cameras and 2 card machines?"_
        - 🔐 **Check a website's security** — HTTPS certificate, security headers, SPF/DMARC email spoofing protection. _Try: "Is example.com secure?"_
        - 🛡️ **Score your security habits** — a 10-point checklist for small businesses. _Try: "Run the security checklist"_

        Every answer comes with a downloadable report. I work fully offline-first; if an OpenAI-compatible key is configured I'll use it to plan and summarise.
        """;
}
