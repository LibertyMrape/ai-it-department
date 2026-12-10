using System.Text.RegularExpressions;

namespace AiItDepartment.Core.Agent;

/// <summary>Extracts yes/no checklist answers from free text like "we have MFA and antivirus but no backups".</summary>
public static partial class ChecklistParser
{
    private static readonly (string Id, string Pattern)[] Keywords =
    [
        ("backup-test", @"\b(test(ed)?\s+(our\s+|a\s+)?(backups?|restores?)|restore[sd]?\s+test|test restores?)\b"),
        ("backups", @"\b(backups?|back\s*up|backed up)\b"),
        ("mfa", @"\b(mfa|2fa|two[- ]factor|multi[- ]factor)\b"),
        ("updates", @"\b(auto(matic)?\s*updates?|updates?|patch(ing|ed)?)\b"),
        ("antivirus", @"\b(anti-?virus|defender|endpoint protection|edr)\b"),
        ("passwords", @"\b(password manager|unique passwords?|bitwarden|1password)\b"),
        ("wifi", @"\b(guest (wi-?fi|network)|wpa[23])\b"),
        ("training", @"\b(training|phishing awareness|phishing training)\b"),
        ("admin", @"\b(non-?admin|standard user|least privilege)\b"),
        ("offboarding", @"\b(offboard\w*|leavers?|remove (their )?accounts)\b"),
    ];

    [GeneratedRegex(@",|;|\.|\bbut\b|\band\b|\balso\b", RegexOptions.IgnoreCase)]
    private static partial Regex ClauseSplit();

    [GeneratedRegex(@"\b(no|not|don'?t|do not|never|without|lack|missing|haven'?t|none)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Negation();

    public static Dictionary<string, bool> Parse(string text)
    {
        var answers = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var negateCarry = false;
        foreach (var raw in ClauseSplit().Split(text ?? string.Empty))
        {
            var clause = raw.Trim();
            if (clause.Length == 0) continue;
            var hits = Keywords.Where(k => Regex.IsMatch(clause, k.Pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200))).Select(k => k.Id).ToList();
            // "backup-test" is more specific than "backups": if both match the same clause, keep the specific one.
            if (hits.Contains("backup-test")) hits.Remove("backups");
            var negated = Negation().IsMatch(clause);
            if (hits.Count == 0)
            {
                negateCarry = negated; // "we don't have" , "mfa" -> carry negation forward
                continue;
            }

            foreach (var id in hits)
            {
                answers[id] = !(negated || negateCarry);
            }

            negateCarry = false;
        }

        return answers;
    }
}
