using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Core.Security;

public sealed record ChecklistItem(string Id, string Question, int Weight, string Why, string Fix);

public sealed record ChecklistResult(int Score, int MaxScore, double Percent, string Grade, IReadOnlyList<ChecklistItem> Passed, IReadOnlyList<ChecklistItem> Missing)
{
    public AgentReport ToReport() => ChecklistScoring.ToReport(this, SecurityChecklist.Items, "Small-Business Security Checklist", "checklist");
}

/// <summary>Shared scoring and report building for weighted yes/no checklists.</summary>
public static class ChecklistScoring
{
    public static ChecklistResult Score(IReadOnlyList<ChecklistItem> items, IReadOnlyDictionary<string, bool> answers)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(answers);
        var passed = items.Where(i => answers.TryGetValue(i.Id, out var yes) && yes).ToList();
        var missing = items.Except(passed).OrderByDescending(i => i.Weight).ToList();
        var max = items.Sum(i => i.Weight);
        var score = passed.Sum(i => i.Weight);
        var pct = max == 0 ? 100 : Math.Round(100.0 * score / max, 0);
        return new ChecklistResult(score, max, pct, SecurityAnalyzer.Grade(pct), passed, missing);
    }

    public static AgentReport ToReport(ChecklistResult result, IReadOnlyList<ChecklistItem> items, string title, string kind, string? note = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(items);
        return new AgentReport
        {
            Title = title,
            Kind = kind,
            Summary = $"Score {result.Percent:0}/100 (grade {result.Grade}). {result.Missing.Count} improvement(s) recommended, highest impact first.",
            Sections =
            [
                new ReportSection
                {
                    Heading = "Results",
                    Body = note,
                    TableHeaders = ["Control", "Status", "Weight"],
                    TableRows = [.. items.Select(i => (IReadOnlyList<string>)[i.Question, result.Passed.Contains(i) ? "✅ yes" : "❌ no", i.Weight.ToString(System.Globalization.CultureInfo.InvariantCulture)])],
                },
                new ReportSection
                {
                    Heading = "What to do next",
                    Findings = [.. result.Missing.Select(m => new Finding(m.Weight >= 10 ? Severity.Critical : Severity.Warning, m.Question, m.Why, [m.Fix]))],
                },
            ],
        };
    }
}

/// <summary>Ten weighted controls that matter most for a small business without IT staff (total 100 points).</summary>
public static class SecurityChecklist
{
    public static readonly IReadOnlyList<ChecklistItem> Items =
    [
        new("mfa", "Multi-factor authentication on email and admin accounts", 15, "Stolen passwords are the #1 way attackers get in; MFA blocks over 99% of automated account takeovers.", "Turn on MFA (authenticator app) for every email account, starting with the owner and finance staff."),
        new("backups", "Automatic backups with an off-site/cloud copy", 15, "Ransomware, theft and fire destroy local data — only an off-site copy saves you.", "Follow the 3-2-1 rule: 3 copies, 2 media, 1 off-site. Use a cloud backup service with versioning."),
        new("backup-test", "A backup restore was tested in the last 90 days", 10, "Untested backups often fail exactly when you need them.", "Pick one file and one whole PC each quarter and do a test restore."),
        new("updates", "Automatic updates on all PCs, phones and the router", 10, "Most attacks use vulnerabilities that already have a patch.", "Enable automatic Windows/macOS updates and check the router admin page for firmware updates monthly."),
        new("antivirus", "Endpoint protection (antivirus) on every computer", 10, "Stops common malware and ransomware before it spreads.", "Microsoft Defender is free and good — make sure it is on and not disabled by old third-party software."),
        new("passwords", "Unique passwords stored in a password manager", 10, "Reused passwords mean one leak unlocks everything.", "Roll out a business password manager and remove passwords written on paper/spreadsheets."),
        new("wifi", "Separate guest Wi-Fi; staff Wi-Fi uses WPA2/WPA3 with a strong password", 8, "Customers and visitors should never be on the same network as your POS and PCs.", "Enable the router's guest network and change the default admin password."),
        new("training", "Staff receive phishing awareness training at least yearly", 8, "Most breaches start with a convincing email.", "Run a 30-minute session on spotting fake invoices and login pages; repeat yearly."),
        new("admin", "Staff use non-administrator accounts for daily work", 7, "Limits what malware can do if someone clicks a bad link.", "Create standard user accounts; keep one separate admin account for installs."),
        new("offboarding", "Accounts and access are removed the day someone leaves", 7, "Former staff (or their leaked passwords) keep access otherwise.", "Keep a simple leaver checklist: email, cloud apps, Wi-Fi password, alarm codes."),
    ];

    public static ChecklistResult Score(IReadOnlyDictionary<string, bool> answers) => ChecklistScoring.Score(Items, answers);
}
