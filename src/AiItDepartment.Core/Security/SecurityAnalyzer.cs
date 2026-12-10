using System.Globalization;
using System.Text.RegularExpressions;
using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Core.Security;

/// <summary>Pure grading logic for TLS, HTTP security headers, SPF/DMARC and exposed ports.</summary>
public static partial class SecurityAnalyzer
{
    public static readonly IReadOnlyDictionary<int, (string Service, bool Risky)> CommonPorts = new Dictionary<int, (string, bool)>
    {
        [21] = ("FTP", true),
        [22] = ("SSH", false),
        [23] = ("Telnet", true),
        [25] = ("SMTP", false),
        [80] = ("HTTP", false),
        [443] = ("HTTPS", false),
        [445] = ("SMB (Windows file sharing)", true),
        [1433] = ("Microsoft SQL Server", true),
        [3306] = ("MySQL", true),
        [3389] = ("Remote Desktop (RDP)", true),
        [5900] = ("VNC", true),
        [8080] = ("HTTP alternate", false),
    };

    [GeneratedRegex(@"^(?=.{1,253}$)(?!-)([a-z0-9-]{1,63}(?<!-)\.)+[a-z]{2,63}$", RegexOptions.IgnoreCase)]
    private static partial Regex DomainRegex();

    [GeneratedRegex(@"max-age\s*=\s*""?(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex MaxAgeRegex();

    [GeneratedRegex(@"\bp\s*=\s*(none|quarantine|reject)", RegexOptions.IgnoreCase)]
    private static partial Regex DmarcPolicyRegex();

    /// <summary>Accepts "https://www.Example.com/path" and returns "www.example.com", or null if invalid.</summary>
    public static string? NormaliseDomain(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var s = input.Trim().ToLowerInvariant();
        if (s.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(s, UriKind.Absolute, out var uri))
        {
            s = uri.Host;
        }

        s = s.Split('/', '?', '#')[0].Split(':')[0].TrimEnd('.');
        return DomainRegex().IsMatch(s) ? s : null;
    }

    /// <summary>The registrable-ish domain used for mail records (strips a leading "www.").</summary>
    public static string MailDomain(string host) =>
        host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;

    public static ScoredFindings AnalyzeTls(TlsInfo tls, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tls);
        var f = new List<Finding>();
        const int max = 30;
        if (!tls.Connected)
        {
            f.Add(new Finding(Severity.Critical, "HTTPS not available",
                $"Could not establish a TLS connection to {tls.Host}:443 ({tls.Error}). Visitors' data is not protected in transit.",
                ["Enable HTTPS with a free certificate from Let's Encrypt (most hosts have a one-click option).", "Redirect all http:// traffic to https://."]));
            return new ScoredFindings(0, max, f);
        }

        var score = max;
        if (tls.NotAfter is { } exp)
        {
            var days = (int)Math.Floor((exp - now).TotalDays);
            if (days < 0)
            {
                score -= 30;
                f.Add(new Finding(Severity.Critical, "Certificate expired",
                    $"The certificate expired {-days} day(s) ago ({exp:yyyy-MM-dd}). Browsers show a full-page security warning.",
                    ["Renew the certificate immediately.", "Turn on auto-renewal (Let's Encrypt / your host's control panel)."]));
            }
            else if (days <= 14)
            {
                score -= 15;
                f.Add(new Finding(Severity.Critical, "Certificate expires very soon",
                    $"The certificate expires in {days} day(s) on {exp:yyyy-MM-dd}.",
                    ["Renew now and confirm auto-renewal is working."]));
            }
            else if (days <= 30)
            {
                score -= 5;
                f.Add(new Finding(Severity.Warning, "Certificate expires within 30 days",
                    $"Expires {exp:yyyy-MM-dd} ({days} days).", ["Check that auto-renewal is configured."]));
            }
            else
            {
                f.Add(Finding.Ok("Certificate valid", $"Expires {exp:yyyy-MM-dd} ({days} days), issued by {ShortName(tls.Issuer)}."));
            }
        }

        if (!tls.ChainValid || !tls.NameMatches)
        {
            score -= 15;
            f.Add(new Finding(Severity.Critical, "Certificate not trusted",
                !tls.NameMatches ? "The certificate does not match the domain name." : "The certificate chain is not trusted (self-signed or missing intermediate).",
                ["Install a certificate from a public CA that covers this exact hostname.", "Include the full intermediate chain on the server."]));
        }

        switch (tls.Protocol)
        {
            case "TLS 1.3":
                f.Add(Finding.Ok("Modern TLS", "Negotiated TLS 1.3."));
                break;
            case "TLS 1.2":
                f.Add(Finding.Ok("TLS 1.2", "Negotiated TLS 1.2 (acceptable; TLS 1.3 is better)."));
                break;
            default:
                score -= 10;
                f.Add(new Finding(Severity.Critical, "Outdated TLS protocol",
                    $"Negotiated {tls.Protocol}. TLS 1.0/1.1 are deprecated and insecure.",
                    ["Disable TLS 1.0 and 1.1 on the server; enable TLS 1.2 and 1.3."]));
                break;
        }

        return new ScoredFindings(Math.Max(0, score), max, f);
    }

    public static IReadOnlyList<HeaderGrade> GradeHeaders(IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        string? H(string name) => headers.TryGetValue(name, out var v) ? v : null;
        var grades = new List<HeaderGrade>();

        var hsts = H("Strict-Transport-Security");
        var maxAge = hsts is null ? 0 : long.Parse(MaxAgeRegex().Match(hsts) is { Success: true } mm ? mm.Groups[1].Value : "0", CultureInfo.InvariantCulture);
        grades.Add(new("Strict-Transport-Security", hsts is not null, hsts,
            hsts is null ? 0 : maxAge >= 15_552_000 ? 25 : 12, 25,
            hsts is null ? "Add 'Strict-Transport-Security: max-age=31536000; includeSubDomains' so browsers always use HTTPS."
                : maxAge >= 15_552_000 ? "Good." : "Increase max-age to at least 15552000 (180 days)."));

        var csp = H("Content-Security-Policy");
        var cspWeak = csp is not null && (csp.Contains("'unsafe-inline'", StringComparison.OrdinalIgnoreCase) || csp.Contains("'unsafe-eval'", StringComparison.OrdinalIgnoreCase));
        grades.Add(new("Content-Security-Policy", csp is not null, csp,
            csp is null ? 0 : cspWeak ? 15 : 25, 25,
            csp is null ? "Add a Content-Security-Policy to limit where scripts can load from (blocks most XSS)."
                : cspWeak ? "Policy present but allows 'unsafe-inline'/'unsafe-eval'; tighten it." : "Good."));

        var xfo = H("X-Frame-Options");
        var frameAncestors = csp?.Contains("frame-ancestors", StringComparison.OrdinalIgnoreCase) == true;
        grades.Add(new("X-Frame-Options", xfo is not null || frameAncestors, xfo ?? (frameAncestors ? "(via CSP frame-ancestors)" : null),
            xfo is not null || frameAncestors ? 15 : 0, 15,
            xfo is not null || frameAncestors ? "Good." : "Add 'X-Frame-Options: DENY' (or CSP frame-ancestors) to prevent clickjacking."));

        var xcto = H("X-Content-Type-Options");
        var nosniff = xcto?.Contains("nosniff", StringComparison.OrdinalIgnoreCase) == true;
        grades.Add(new("X-Content-Type-Options", xcto is not null, xcto, nosniff ? 15 : 0, 15,
            nosniff ? "Good." : "Add 'X-Content-Type-Options: nosniff'."));

        var rp = H("Referrer-Policy");
        grades.Add(new("Referrer-Policy", rp is not null, rp, rp is null ? 0 : 10, 10,
            rp is null ? "Add 'Referrer-Policy: strict-origin-when-cross-origin'." : "Good."));

        var pp = H("Permissions-Policy");
        grades.Add(new("Permissions-Policy", pp is not null, pp, pp is null ? 0 : 10, 10,
            pp is null ? "Add a Permissions-Policy to switch off camera/microphone/geolocation you don't use." : "Good."));

        return grades;
    }

    public static int HeaderScore(IReadOnlyList<HeaderGrade> grades)
    {
        ArgumentNullException.ThrowIfNull(grades);
        var max = grades.Sum(g => g.MaxPoints);
        return max == 0 ? 0 : (int)Math.Round(100.0 * grades.Sum(g => g.Points) / max);
    }

    public static ScoredFindings AnalyzeSpf(IReadOnlyList<string> txtRecords, string domain)
    {
        ArgumentNullException.ThrowIfNull(txtRecords);
        const int max = 12;
        var spf = txtRecords.Where(t => t.TrimStart().StartsWith("v=spf1", StringComparison.OrdinalIgnoreCase)).ToList();
        if (spf.Count == 0)
        {
            return new(0, max, [new Finding(Severity.Warning, "No SPF record",
                $"{domain} has no SPF record, so anyone can send email pretending to be you.",
                ["Add a TXT record like 'v=spf1 include:<your email provider> -all'. Your email provider documents the exact value."])]);
        }

        if (spf.Count > 1)
        {
            return new(2, max, [new Finding(Severity.Critical, "Multiple SPF records",
                "More than one SPF record exists; receivers treat this as an error and SPF fails.",
                ["Merge them into a single 'v=spf1 ...' TXT record."])]);
        }

        var rec = spf[0].Trim();
        if (rec.EndsWith("+all", StringComparison.OrdinalIgnoreCase))
        {
            return new(2, max, [new Finding(Severity.Critical, "SPF allows everyone (+all)", $"Record: {rec}", ["Change '+all' to '-all' (or '~all' while testing)."])]);
        }

        if (rec.EndsWith("?all", StringComparison.OrdinalIgnoreCase) || !rec.Contains("all", StringComparison.OrdinalIgnoreCase))
        {
            return new(6, max, [new Finding(Severity.Warning, "SPF is neutral", $"Record: {rec}", ["End the record with '-all' or '~all' so spoofed mail is rejected."])]);
        }

        return rec.EndsWith("~all", StringComparison.OrdinalIgnoreCase)
            ? new(10, max, [new Finding(Severity.Info, "SPF present (soft fail)", $"Record: {rec}", ["When confident all senders are listed, switch '~all' to '-all'."])])
            : new(max, max, [Finding.Ok("SPF present (hard fail)", $"Record: {rec}")]);
    }

    public static ScoredFindings AnalyzeDmarc(IReadOnlyList<string> txtRecords, string domain)
    {
        ArgumentNullException.ThrowIfNull(txtRecords);
        const int max = 13;
        var dmarc = txtRecords.FirstOrDefault(t => t.TrimStart().StartsWith("v=DMARC1", StringComparison.OrdinalIgnoreCase));
        if (dmarc is null)
        {
            return new(0, max, [new Finding(Severity.Warning, "No DMARC record",
                $"_dmarc.{domain} is missing, so receiving servers don't know what to do with mail that fails SPF/DKIM.",
                [$"Add a TXT record at _dmarc.{domain}: 'v=DMARC1; p=none; rua=mailto:dmarc@{domain}' to start monitoring.",
                 "After 2–4 weeks of clean reports, move to p=quarantine, then p=reject."])]);
        }

        var policy = DmarcPolicyRegex().Match(dmarc) is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : "none";
        return policy switch
        {
            "reject" => new(max, max, [Finding.Ok("DMARC enforced (reject)", $"Record: {dmarc}")]),
            "quarantine" => new(11, max, [Finding.Ok("DMARC enforced (quarantine)", $"Record: {dmarc}")]),
            _ => new(6, max, [new Finding(Severity.Warning, "DMARC in monitor-only mode",
                $"Record: {dmarc}. p=none reports spoofing but does not block it.",
                ["Review the aggregate reports, then move to p=quarantine and eventually p=reject."])]),
        };
    }

    public static ScoredFindings AnalyzePorts(IReadOnlyList<PortResult> ports)
    {
        ArgumentNullException.ThrowIfNull(ports);
        const int max = 15;
        var f = new List<Finding>();
        var risky = ports.Where(p => p.Open && p.Risky).ToList();
        foreach (var p in risky)
        {
            f.Add(new Finding(Severity.Critical, $"Port {p.Port} ({p.Service}) is open to the internet",
                $"{p.Service} exposed publicly is a top cause of ransomware and data breaches in small businesses.",
                p.Port == 3389
                    ? ["Close port 3389 on the router/firewall.", "Use a VPN for remote access instead.", "Enable account lockout and MFA."]
                    : [$"Close port {p.Port} on the firewall unless it is absolutely required.", "If required, restrict it to known IP addresses or put it behind a VPN."]));
        }

        if (ports.Any(p => p.Open && p.Port == 22))
        {
            f.Add(new Finding(Severity.Info, "SSH (22) is open", "Acceptable for servers if password login is disabled.",
                ["Use key-based authentication only.", "Restrict to known IPs where possible."]));
        }

        if (risky.Count == 0)
        {
            var open = ports.Where(p => p.Open).Select(p => p.Port.ToString(CultureInfo.InvariantCulture)).ToList();
            f.Add(Finding.Ok("No risky ports exposed", $"Checked {ports.Count} common ports; open: {(open.Count == 0 ? "none" : string.Join(", ", open))}."));
        }

        return new(Math.Max(0, max - (risky.Count * 8)), max, f);
    }

    public static string Grade(double percent) => percent switch
    {
        >= 90 => "A",
        >= 80 => "B",
        >= 70 => "C",
        >= 60 => "D",
        _ => "F",
    };

    private static string ShortName(string? dn)
    {
        if (string.IsNullOrEmpty(dn)) return "unknown";
        var cn = dn.Split(',').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("O=", StringComparison.Ordinal) || p.StartsWith("CN=", StringComparison.Ordinal));
        return cn is null ? dn : cn[(cn.IndexOf('=', StringComparison.Ordinal) + 1)..];
    }
}
