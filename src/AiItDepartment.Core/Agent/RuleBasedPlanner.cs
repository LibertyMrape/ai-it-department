using System.Globalization;
using System.Text.RegularExpressions;
using AiItDepartment.Core.Security;

namespace AiItDepartment.Core.Agent;

/// <summary>
/// Offline intent router: weighted keyword scoring + regex argument extraction. No API key, no network, fully deterministic.
/// </summary>
public sealed partial class RuleBasedPlanner : IIntentPlanner
{
    private static readonly (Intent Intent, string Pattern, double Weight)[] Rules =
    [
        (Intent.NetworkDiagnosis, @"\bslow\b", 2),
        (Intent.NetworkDiagnosis, @"\b(lag|laggy|buffer\w*|drop\w*|disconnect\w*|freez\w*|unstable|offline|down)\b", 2),
        (Intent.NetworkDiagnosis, @"\b(ping|latency|jitter|packet loss|dns|speed ?test|throughput)\b", 3),
        (Intent.NetworkDiagnosis, @"\b(wi-?fi|wifi|router|network|connection|connectivity)\b", 1),
        (Intent.NetworkDiagnosis, @"\b(diagnos\w*|troubleshoot\w*|test my|check my (internet|network|connection))\b", 2.5),
        (Intent.NetworkDiagnosis, @"\binternet\b", 1),
        (Intent.Sizing, @"\b(how much bandwidth|bandwidth|what (internet|plan|package)|which (internet|plan|package))\b", 3),
        (Intent.Sizing, @"\b(size|sizing|recommend\w*|upgrade|need|budget|cost|quote|tier)\b", 1.2),
        (Intent.Sizing, @"\b(staff|employees|people|users|workers|cameras?|cctv|pos|tills?|backup|cloud storage|email hosting|video calls?)\b", 1.2),
        (Intent.Sizing, @"\b(fibre|fiber|lte|satellite|mbps)\b", 1),
        (Intent.SecurityScan, @"\b(ssl|tls|https|certificate|cert|hsts|csp|security headers?|spf|dmarc|spoof\w*|open ports?|port scan)\b", 3),
        (Intent.SecurityScan, @"\b(secure|security|hack\w*|vulnerab\w*|scan)\b", 1.5),
        (Intent.SecurityScan, @"\b(website|domain|site)\b", 1),
        (Intent.SecurityChecklist, @"\b(checklist|audit|best practices?|security score|security posture|how secure is (my|our) (business|company|office))\b", 4),
        (Intent.SecurityChecklist, @"\b(mfa|2fa|two-factor|antivirus|password manager|phishing|ransomware)\b", 1.5),
        (Intent.ListPlans, @"\b(list|show|see|available)\b.{0,20}\b(plans|packages|catalogue|catalog|prices|pricing)\b", 5),
        (Intent.Help, @"^\s*(hi|hello|hey|help|what can you do|who are you|\?)\W*$", 6),
        (Intent.Help, @"\b(what can you do|how do you work|help me)\b", 2),
    ];

    [GeneratedRegex(@"(?<![@\w.-])((?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63})(?![\w-])", RegexOptions.IgnoreCase)]
    private static partial Regex DomainCandidate();

    [GeneratedRegex(@"(\d+)\s*(?:full[- ]time\s+)?(?:staff|employees|people|users|workers|team members|person)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StaffRx();

    [GeneratedRegex(@"(\d+)\s*(?:devices|laptops|computers|pcs|phones|tablets)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DevicesRx();

    [GeneratedRegex(@"(\d+)\s*(?:video\s*calls?|calls|meetings|zoom calls|teams calls)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CallsRx();

    [GeneratedRegex(@"(\d+)\s*(?:cctv\s*)?(?:cameras?|cctv)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CctvRx();

    [GeneratedRegex(@"(\d+)\s*(?:pos|tills?|card machines?|point[- ]of[- ]sale)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PosRx();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*(?:gb|gigabytes?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex GbRx();

    [GeneratedRegex(@"(\d+)\s*(?:cloud\s*apps?|apps|saas)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AppsRx();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*(?:mbps|mb/s|meg)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MbpsRx();

    [GeneratedRegex(@"\b(no|without|not available|unavailable|can't get|cannot get)\b.{0,15}\bfib(re|er)\b|\bfib(re|er)\b.{0,15}\b(not available|unavailable)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NoFibreRx();

    [GeneratedRegex(@"\b(i own|we own|our own|my own|i am authori[sz]ed|we are authori[sz]ed|i have permission|with permission)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OwnershipRx();

    [GeneratedRegex(@"\b(ports?|port scan)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PortsRx();

    [GeneratedRegex(@"\b(cloud recording|record to the cloud|stream to the cloud|cloud cctv)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CloudCctvRx();

    public AgentPlan Plan(string message)
    {
        message ??= string.Empty;
        var text = message.Trim();
        var scores = Enum.GetValues<Intent>().ToDictionary(i => i, _ => 0.0);
        foreach (var (intent, pattern, weight) in Rules)
        {
            if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)))
            {
                scores[intent] += weight;
            }
        }

        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var domain = ExtractDomain(text);
        if (domain is not null)
        {
            args["domain"] = domain;
            scores[Intent.SecurityScan] += 3;
        }

        var sizingArgs = ExtractSizing(text);
        if (sizingArgs.Count > 0)
        {
            scores[Intent.Sizing] += 1.5 * sizingArgs.Count;
            foreach (var kv in sizingArgs) args[kv.Key] = kv.Value;
        }

        if (MbpsRx().Match(text) is { Success: true } mbps)
        {
            args["expectedDownMbps"] = mbps.Groups[1].Value;
        }

        if (PortsRx().IsMatch(text))
        {
            args["scanPorts"] = "true";
            args["ownershipConfirmed"] = OwnershipRx().IsMatch(text) ? "true" : "false";
        }

        var best = scores.OrderByDescending(kv => kv.Value).ThenBy(kv => Priority(kv.Key)).First();
        if (best.Value <= 0)
        {
            return new AgentPlan(Intent.Help, 0.2, args, "No known keywords — showing what I can do.");
        }

        // Security scan without a domain is not actionable; the checklist is the useful fallback.
        var chosen = best.Key;
        if (chosen == Intent.SecurityScan && domain is null)
        {
            chosen = Intent.SecurityChecklist;
        }

        var total = scores.Values.Sum();
        var confidence = Math.Round(best.Value / total, 2);
        var others = scores.Where(s => s.Value > 0 && s.Key != best.Key)
            .Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Key} {s.Value:0.#}")).ToList();
        var reason = string.Create(CultureInfo.InvariantCulture, $"Matched {chosen} (score {best.Value:0.#})")
            + (others.Count > 0 ? $"; also considered {string.Join(", ", others)}" : string.Empty);
        return new AgentPlan(chosen, confidence, args, reason);
    }

    private static int Priority(Intent i) => i switch
    {
        Intent.SecurityScan => 0,
        Intent.Sizing => 1,
        Intent.NetworkDiagnosis => 2,
        Intent.SecurityChecklist => 3,
        Intent.ListPlans => 4,
        _ => 5,
    };

    public static string? ExtractDomain(string text)
    {
        foreach (Match m in DomainCandidate().Matches(text ?? string.Empty))
        {
            var candidate = m.Groups[1].Value.TrimEnd('.');
            // Avoid things like "e.g" / "i.e" / file names.
            if (candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || candidate.Length < 4) continue;
            if (SecurityAnalyzer.NormaliseDomain(candidate) is { } d) return d;
        }

        return null;
    }

    public static Dictionary<string, string> ExtractSizing(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Take(Regex rx, string key)
        {
            if (rx.Match(text) is { Success: true } m) d[key] = m.Groups[1].Value;
        }

        Take(StaffRx(), "staff");
        Take(DevicesRx(), "devices");
        Take(CallsRx(), "videoCallsPerDay");
        Take(CctvRx(), "cctvCameras");
        Take(PosRx(), "posTerminals");
        Take(GbRx(), "backupGbPerDay");
        Take(AppsRx(), "cloudApps");
        if (CloudCctvRx().IsMatch(text)) d["cctvCloudRecording"] = "true";
        if (NoFibreRx().IsMatch(text)) d["availableTechnologies"] = "LTE,Satellite";
        return d;
    }
}
