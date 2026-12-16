using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiItDepartment.Core.Monitoring;
using AiItDepartment.Core.Reporting;
using AiItDepartment.Core.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AiItDepartment.Api.Platform;

public static class ReportJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(AgentReport report) => JsonSerializer.Serialize(report, Options);

    public static AgentReport? Deserialize(string json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<AgentReport>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Runs website checks, records office agent reports, raises and clears alerts, and keeps history tidy.</summary>
public sealed partial class MonitoringService(
    AppDbContext db,
    SecurityScanService security,
    AlertService alerts,
    IOptions<MonitoringOptions> options,
    TimeProvider clock,
    ILogger<MonitoringService> log)
{
    public const int MaxReportJsonChars = 256_000;

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex Slug();

    private static string KeyPart(string s) => Slug().Replace(s.ToLowerInvariant(), "-").Trim('-');

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static DateTime NextScan(DateTime from, ScanFrequency f) => f == ScanFrequency.Weekly ? from.AddDays(7) : from.AddDays(1);

    public async Task<CheckRun> ScanSiteAsync(MonitoredSite site, string source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(site);
        var now = Now;
        site.NextScanAt = NextScan(now, site.Frequency);
        SecurityScanResult result;
        try
        {
            result = await security.ScanAsync(site.Domain, new SecurityScanOptions(), ct).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            site.LastScanAt = now;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await alerts.RaiseAsync(site.OrganisationId, $"site:{site.Id}:unreachable", AlertSeverity.Warning,
                $"{site.Domain} could not be checked", ex.UserMessage(), ct).ConfigureAwait(false);
            throw;
        }

        var previous = site.LastScore;
        var run = new CheckRun
        {
            OrganisationId = site.OrganisationId,
            Kind = CheckKind.WebsiteSecurity,
            Subject = site.Domain,
            SiteId = site.Id,
            Score = result.ScorePercent,
            Grade = result.Grade,
            Summary = result.Report.Summary,
            ReportJson = ReportJson.Serialize(result.Report),
            Source = source,
            CreatedAt = now,
        };
        db.CheckRuns.Add(run);
        site.LastScanAt = now;
        site.LastScore = result.ScorePercent;
        site.LastGrade = result.Grade;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        await alerts.ResolveAsync(site.OrganisationId, $"site:{site.Id}:unreachable", "system", ct).ConfigureAwait(false);
        var present = new List<string>();
        foreach (var f in result.Report.AllFindings.Where(f => f.Severity == Severity.Critical))
        {
            var key = $"site:{site.Id}:f:{KeyPart(f.Title)}";
            present.Add(key);
            await alerts.RaiseAsync(site.OrganisationId, key, AlertSeverity.Critical, $"{site.Domain}: {f.Title}", f.Detail, ct).ConfigureAwait(false);
        }

        var dropKey = $"site:{site.Id}:drop";
        if (previous is { } prev && result.ScorePercent <= prev - 10)
        {
            present.Add(dropKey);
            await alerts.RaiseAsync(site.OrganisationId, dropKey, AlertSeverity.Warning, $"{site.Domain}: security score dropped",
                string.Create(CultureInfo.InvariantCulture, $"The score fell from {prev:0} to {result.ScorePercent:0} (grade {result.Grade}). Something on the website or email settings changed."), ct).ConfigureAwait(false);
        }

        await alerts.ResolveMissingAsync(site.OrganisationId, $"site:{site.Id}:", present, "system", ct).ConfigureAwait(false);
        return run;
    }

    public async Task<CheckRun> RecordHeartbeatAsync(Office office, AgentHeartbeat hb, string? publicIp, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(office);
        ArgumentNullException.ThrowIfNull(hb);
        var now = Now;
        var reportJson = hb.Report is null ? string.Empty : ReportJson.Serialize(hb.Report);
        if (reportJson.Length > MaxReportJsonChars) reportJson = string.Empty;

        office.LastSeenAt = now;
        office.LastVerdict = Clip(hb.Verdict, 20);
        office.Hostname = Clip(hb.Hostname, 80);
        office.Os = Clip(hb.Os, 120);
        office.AgentVersion = Clip(hb.AgentVersion, 20);
        office.SupportedFixes = string.Join(',', (hb.SupportedFixes ?? []).Where(id => AiItDepartment.Core.Fixes.FixCatalogue.Find(id) is not null).Distinct().Take(30));
        office.LastPublicIp = publicIp;

        var run = new CheckRun
        {
            OrganisationId = office.OrganisationId,
            Kind = CheckKind.OfficeNetwork,
            Subject = office.Name,
            OfficeId = office.Id,
            Verdict = office.LastVerdict,
            DownloadMbps = hb.DownloadMbps,
            Score = hb.Verdict switch { "Healthy" => 100, "Degraded" => 60, "Poor" => 20, _ => null },
            Summary = Clip(hb.Summary, 1000) ?? string.Empty,
            ReportJson = reportJson,
            Source = "agent",
            CreatedAt = now,
        };
        db.CheckRuns.Add(run);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        await alerts.ResolveAsync(office.OrganisationId, $"office:{office.Id}:offline", "system", ct).ConfigureAwait(false);
        var present = new List<string>();
        foreach (var f in hb.Report?.AllFindings.Where(f => f.Severity == Severity.Critical) ?? [])
        {
            var key = $"office:{office.Id}:f:{KeyPart(f.Title)}";
            present.Add(key);
            await alerts.RaiseAsync(office.OrganisationId, key, AlertSeverity.Critical, $"{office.Name}: {Clip(f.Title, 120)}", Clip(f.Detail, 500) ?? string.Empty, ct).ConfigureAwait(false);
        }

        await alerts.ResolveMissingAsync(office.OrganisationId, $"office:{office.Id}:f:", present, "system", ct).ConfigureAwait(false);
        return run;
    }

    /// <summary>One scheduler tick: due website scans, offline offices, expired fix requests and old data.</summary>
    public async Task RunDueAsync(CancellationToken ct = default)
    {
        var now = Now;
        var due = await db.Sites.Where(s => s.NextScanAt <= now).OrderBy(s => s.NextScanAt).Take(20).ToListAsync(ct).ConfigureAwait(false);
        foreach (var site in due)
        {
            try
            {
                await ScanSiteAsync(site, "scheduled", ct).ConfigureAwait(false);
            }
            catch (ArgumentException)
            {
                // Already recorded as an alert.
            }
#pragma warning disable CA1031 // One bad site must not stop the scheduler.
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogScanFailed(log, ex, site.Domain);
            }
#pragma warning restore CA1031
        }

        await CheckOfflineAsync(now, ct).ConfigureAwait(false);
        await ExpireFixJobsAsync(now, ct).ConfigureAwait(false);
        await PruneAsync(now, ct).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Scheduled scan of {Domain} failed")]
    private static partial void LogScanFailed(ILogger logger, Exception ex, string domain);

    public async Task CheckOfflineAsync(DateTime now, CancellationToken ct = default)
    {
        var cutoff = now.AddMinutes(-options.Value.OfflineAfterMinutes);
        var offline = await db.Offices.Where(o => o.RevokedAt == null && o.LastSeenAt != null && o.LastSeenAt < cutoff).ToListAsync(ct).ConfigureAwait(false);
        foreach (var o in offline)
        {
            await alerts.RaiseAsync(o.OrganisationId, $"office:{o.Id}:offline", AlertSeverity.Critical, $"{o.Name} has gone quiet",
                string.Create(CultureInfo.InvariantCulture, $"The office agent last reported at {o.LastSeenAt:yyyy-MM-dd HH:mm} UTC. The internet, power or the office computer may be down."), ct).ConfigureAwait(false);
        }
    }

    public async Task ExpireFixJobsAsync(DateTime now, CancellationToken ct = default)
    {
        var stale = await db.FixJobs
            .Where(j => (j.Status == FixJobStatus.AwaitingApproval || j.Status == FixJobStatus.Queued || j.Status == FixJobStatus.Dispatched) && j.ExpiresAt < now)
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var j in stale)
        {
            j.Status = FixJobStatus.Expired;
            j.CompletedAt = now;
            j.ResultMessage = "Expired before it was approved or run.";
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task PruneAsync(DateTime now, CancellationToken ct = default)
    {
        var historyCutoff = now.AddMonths(-options.Value.RetentionMonths);
        var auditCutoff = now.AddMonths(-options.Value.AuditRetentionMonths);
        await db.CheckRuns.Where(c => c.CreatedAt < historyCutoff).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Alerts.Where(a => a.ResolvedAt != null && a.ResolvedAt < historyCutoff).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.HelpRequests.Where(h => h.CreatedAt < historyCutoff).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Audit.Where(a => a.CreatedAt < auditCutoff).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    private static string? Clip(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

/// <summary>Runs <see cref="MonitoringService.RunDueAsync"/> on a timer.</summary>
public sealed partial class MonitoringScheduler(IServiceScopeFactory scopes, IOptions<MonitoringOptions> options, ILogger<MonitoringScheduler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(10, options.Value.TickSeconds)));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<MonitoringService>().RunDueAsync(stoppingToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Keep the scheduler alive.
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogTickFailed(log, ex);
            }
#pragma warning restore CA1031
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Monitoring tick failed")]
    private static partial void LogTickFailed(ILogger logger, Exception ex);
}
