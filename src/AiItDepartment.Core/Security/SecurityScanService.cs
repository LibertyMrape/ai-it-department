using System.Globalization;
using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Core.Security;

public sealed record SecurityScanResult(
    string Domain,
    TlsInfo Tls,
    HttpProbeResult Http,
    IReadOnlyList<HeaderGrade> Headers,
    IReadOnlyList<string> SpfTxt,
    IReadOnlyList<string> DmarcTxt,
    IReadOnlyList<PortResult>? Ports,
    double ScorePercent,
    string Grade,
    AgentReport Report);

/// <summary>Orchestrates the external security check of a domain and grades it A–F.</summary>
/// <summary>Helpers for showing argument errors to people.</summary>
public static class ArgumentExceptionExtensions
{
    /// <summary>The message without .NET's " (Parameter 'x')" suffix.</summary>
    public static string UserMessage(this ArgumentException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex.ParamName is null ? ex.Message : ex.Message.Replace($" (Parameter '{ex.ParamName}')", string.Empty, StringComparison.Ordinal);
    }
}

public sealed class SecurityScanService(ISecurityProbe probe, TimeProvider? clock = null, IHostGuard? guard = null)
{
    public const string NotPublicMessage = "Only public websites can be checked from here. That address points to a private or internal network.";
    public const string NotFoundMessage = "I couldn't find that address on the internet. Check the spelling, or use your public website's address.";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Maximum score when any critical finding exists.</summary>
    public const double CriticalCap = 74;

    public const string ConsentWarning =
        "Port scanning is only permitted on systems you own or have written permission to test. Scanning other people's systems may be illegal.";

    public async Task<SecurityScanResult> ScanAsync(string domainInput, SecurityScanOptions? options = null, CancellationToken ct = default)
    {
        options ??= new SecurityScanOptions();
        var domain = SecurityAnalyzer.NormaliseDomain(domainInput)
            ?? throw new ArgumentException($"'{domainInput}' is not a valid domain name.", nameof(domainInput));
        if (options.ScanPorts && !options.OwnershipConfirmed)
        {
            throw new InvalidOperationException(ConsentWarning + " Confirm ownership to enable port checks.");
        }

        if (guard is not null)
        {
            var check = await guard.CheckAsync(domain, ct).ConfigureAwait(false);
            if (check == HostCheck.NotFound) throw new ArgumentException(NotFoundMessage, nameof(domainInput));
            if (check != HostCheck.Allowed) throw new ArgumentException(NotPublicMessage, nameof(domainInput));
        }

        var mailDomain = SecurityAnalyzer.MailDomain(domain);
        var tlsTask = probe.GetTlsInfoAsync(domain, 443, ct);
        var httpTask = probe.GetHttpAsync(domain, ct);
        var spfTask = probe.GetTxtRecordsAsync(mailDomain, ct);
        var dmarcTask = probe.GetTxtRecordsAsync("_dmarc." + mailDomain, ct);
        Task<PortResult[]>? portsTask = null;
        if (options.ScanPorts)
        {
            var ports = options.Ports ?? [.. SecurityAnalyzer.CommonPorts.Keys];
            portsTask = Task.WhenAll(ports.Select(async p =>
            {
                var known = SecurityAnalyzer.CommonPorts.TryGetValue(p, out var info) ? info : ("unknown", false);
                return new PortResult(p, known.Item1, await probe.IsPortOpenAsync(domain, p, options.PortTimeoutMs, ct).ConfigureAwait(false), known.Item2);
            }));
        }

        await Task.WhenAll(tlsTask, httpTask, spfTask, dmarcTask).ConfigureAwait(false);
        var portResults = portsTask is null ? null : (await portsTask.ConfigureAwait(false)).OrderBy(p => p.Port).ToList();

        var tls = await tlsTask.ConfigureAwait(false);
        var http = await httpTask.ConfigureAwait(false);
        var spf = await spfTask.ConfigureAwait(false);
        var dmarc = await dmarcTask.ConfigureAwait(false);

        var tlsScore = SecurityAnalyzer.AnalyzeTls(tls, _clock.GetUtcNow());
        var headers = SecurityAnalyzer.GradeHeaders(http.Headers);
        var headerPct = SecurityAnalyzer.HeaderScore(headers);
        var spfScore = SecurityAnalyzer.AnalyzeSpf(spf, mailDomain);
        var dmarcScore = SecurityAnalyzer.AnalyzeDmarc(dmarc, mailDomain);
        var portScore = portResults is null ? null : SecurityAnalyzer.AnalyzePorts(portResults);

        // Weighted: TLS 30, headers 30, SPF 12, DMARC 13, (ports 15 when scanned).
        double score = tlsScore.Score + (headerPct * 0.30) + spfScore.Score + dmarcScore.Score + (portScore?.Score ?? 0);
        double max = tlsScore.MaxScore + 30 + spfScore.MaxScore + dmarcScore.MaxScore + (portScore?.MaxScore ?? 0);
        if (http.HttpRedirectsToHttps == false)
        {
            score -= 5;
        }

        var pct = Math.Round(Math.Clamp(100 * score / max, 0, 100), 0);

        // Like SSL Labs: a single critical issue (expired cert, exposed RDP...) caps the grade at C.
        var hasCritical = tlsScore.Findings.Concat(spfScore.Findings).Concat(dmarcScore.Findings).Concat(portScore?.Findings ?? [])
            .Any(f => f.Severity == Severity.Critical);
        if (hasCritical)
        {
            pct = Math.Min(pct, CriticalCap);
        }
        var grade = SecurityAnalyzer.Grade(pct);
        var report = BuildReport(domain, mailDomain, tls, http, headers, headerPct, tlsScore, spfScore, dmarcScore, portResults, portScore, pct, grade);
        return new SecurityScanResult(domain, tls, http, headers, spf, dmarc, portResults, pct, grade, report);
    }

    private static string Shorten(string? s) => s is null ? string.Empty : s.Length <= 140 ? s : s[..140] + "…";

    private static AgentReport BuildReport(
        string domain, string mailDomain, TlsInfo tls, HttpProbeResult http, IReadOnlyList<HeaderGrade> headers, int headerPct,
        ScoredFindings tlsScore, ScoredFindings spf, ScoredFindings dmarc, IReadOnlyList<PortResult>? ports, ScoredFindings? portScore,
        double pct, string grade)
    {
        var all = tlsScore.Findings.Concat(spf.Findings).Concat(dmarc.Findings).Concat(portScore?.Findings ?? []).ToList();
        var critical = all.Count(f => f.Severity == Severity.Critical) + (headerPct < 50 ? 1 : 0);
        var summary = $"{domain} scored {pct.ToString("0", CultureInfo.InvariantCulture)}/100 (grade {grade}). " +
                      (critical == 0 ? "No critical issues found." : $"{critical} critical issue(s) need attention.");

        var httpFindings = new List<Finding>();
        if (!http.Success)
        {
            httpFindings.Add(new Finding(Severity.Warning, "Website did not respond over HTTPS", http.Error ?? "Unknown error", ["Check the site is online and HTTPS is configured."]));
        }

        if (http.HttpRedirectsToHttps == false)
        {
            httpFindings.Add(new Finding(Severity.Warning, "HTTP does not redirect to HTTPS",
                "Visitors typing your address without https:// stay on an unencrypted connection.",
                ["Add a permanent (301) redirect from http:// to https:// in your hosting control panel."]));
        }
        else if (http.HttpRedirectsToHttps == true)
        {
            httpFindings.Add(Finding.Ok("HTTP redirects to HTTPS", "Plain-HTTP visitors are upgraded automatically."));
        }

        httpFindings.AddRange(headers.Where(h => h.Points < h.MaxPoints)
            .Select(h => new Finding(h.Points == 0 ? Severity.Warning : Severity.Info, $"Header: {h.Header}", h.Present ? $"Current value: {Shorten(h.Value)}" : "Missing.", [h.Advice])));

        var sections = new List<ReportSection>
        {
            new()
            {
                Heading = "Score",
                Facts =
                [
                    new("Domain", domain),
                    new("Overall", $"{pct:0}/100 — grade {grade}"),
                    new("HTTPS / TLS", $"{tlsScore.Score}/{tlsScore.MaxScore}"),
                    new("Security headers", $"{headerPct}/100 (grade {SecurityAnalyzer.Grade(headerPct)})"),
                    new("Email spoofing protection (SPF+DMARC)", $"{spf.Score + dmarc.Score}/{spf.MaxScore + dmarc.MaxScore}"),
                    new("Exposed ports", portScore is null ? "not scanned" : $"{portScore.Score}/{portScore.MaxScore}"),
                ],
            },
            new()
            {
                Heading = "HTTPS certificate",
                Facts =
                [
                    new("Protocol", tls.Protocol ?? "—"),
                    new("Issuer", tls.Issuer ?? "—"),
                    new("Valid until", tls.NotAfter?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—"),
                ],
                Findings = tlsScore.Findings,
            },
            new()
            {
                Heading = "Security headers",
                TableHeaders = ["Header", "Present", "Points"],
                TableRows = [.. headers.Select(h => (IReadOnlyList<string>)[h.Header, h.Present ? "yes" : "no", $"{h.Points}/{h.MaxPoints}"])],
                Findings = httpFindings,
            },
            new()
            {
                Heading = $"Email authentication ({mailDomain})",
                Findings = [.. spf.Findings, .. dmarc.Findings],
            },
        };

        if (ports is not null && portScore is not null)
        {
            sections.Add(new ReportSection
            {
                Heading = "Common ports (owner-authorised scan)",
                Body = ConsentWarning,
                TableHeaders = ["Port", "Service", "State"],
                TableRows = [.. ports.Select(p => (IReadOnlyList<string>)[p.Port.ToString(CultureInfo.InvariantCulture), p.Service, p.Open ? (p.Risky ? "OPEN (risky)" : "open") : "closed"])],
                Findings = portScore.Findings,
            });
        }

        return new AgentReport { Title = $"Security Check: {domain}", Summary = summary, Kind = "security", Sections = sections };
    }
}
