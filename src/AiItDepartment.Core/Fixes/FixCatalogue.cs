using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Core.Fixes;

/// <summary>How much a fix could disturb the office if it went wrong.</summary>
public enum FixRisk
{
    Low = 0,
    Medium = 1,
    High = 2,
}

/// <summary>Operating systems a fix knows how to run on.</summary>
[Flags]
public enum FixPlatforms
{
    None = 0,
    Windows = 1,
    Linux = 2,
    MacOs = 4,
    All = Windows | Linux | MacOs,
}

/// <summary>
/// One vetted, allow-listed fix. Staff only ever see <see cref="Title"/>, <see cref="Problem"/> and
/// <see cref="WhatItDoes"/> in plain words; the actual commands live in the office agent, not on the server,
/// so the server can only ever ask an agent to run a fix by its id.
/// </summary>
public sealed record FixDefinition(
    string Id,
    string Title,
    string Problem,
    string WhatItDoes,
    FixRisk Risk,
    bool RequiresElevation,
    bool Reversible,
    FixPlatforms Platforms,
    bool RebootRequired = false)
{
    /// <summary>
    /// Fixes that need administrator rights, or could disturb the office, wait for the organisation's
    /// owner or IT approver to approve them. Low-risk, unprivileged fixes run straight away.
    /// </summary>
    public bool NeedsApproval => RequiresElevation || Risk >= FixRisk.Medium;
}

/// <summary>The fixed list of fixes the platform will ever run. Anything not in here is refused by server and agent.</summary>
public static class FixCatalogue
{
    public const string FlushDns = "flush-dns";
    public const string RenewIp = "renew-ip";
    public const string RestartPrintSpooler = "restart-print-spooler";
    public const string SyncClock = "sync-clock";
    public const string DefenderQuickScan = "defender-quick-scan";
    public const string SetPublicDns = "set-public-dns";
    public const string RestoreDns = "restore-dns";
    public const string ClearTempFiles = "clear-temp-files";

    public static readonly IReadOnlyList<FixDefinition> All =
    [
        new(FlushDns, "Clear the saved website addresses (DNS cache)",
            "Some websites will not open, or open the old version, while others work.",
            "Forgets the website addresses this computer remembered so it looks them up fresh. Nothing else changes.",
            FixRisk.Low, RequiresElevation: false, Reversible: false, FixPlatforms.Windows),
        new(FlushDns + "-unix", "Clear the saved website addresses (DNS cache)",
            "Some websites will not open, or open the old version, while others work.",
            "Forgets the website addresses this computer remembered so it looks them up fresh. Nothing else changes.",
            FixRisk.Low, RequiresElevation: true, Reversible: false, FixPlatforms.Linux | FixPlatforms.MacOs),
        new(RenewIp, "Reconnect to the office router",
            "The computer says 'no internet' or has a strange address while other computers are fine.",
            "Asks the router for a fresh network address. The connection drops for a few seconds.",
            FixRisk.Medium, RequiresElevation: true, Reversible: false, FixPlatforms.Windows),
        new(RestartPrintSpooler, "Unstick the printer queue",
            "Documents are stuck in the print queue and nothing comes out.",
            "Restarts the Windows printing service. Jobs waiting in the queue may need to be printed again.",
            FixRisk.Medium, RequiresElevation: true, Reversible: false, FixPlatforms.Windows),
        new(SyncClock, "Correct the computer clock",
            "Websites show certificate or 'your clock is wrong' errors, or sign-ins fail.",
            "Sets the clock from the internet time servers.",
            FixRisk.Low, RequiresElevation: true, Reversible: false, FixPlatforms.Windows | FixPlatforms.Linux),
        new(DefenderQuickScan, "Run a quick virus scan",
            "The computer is acting strangely, or someone clicked a suspicious link or attachment.",
            "Starts a Microsoft Defender quick scan in the background. Staff can keep working.",
            FixRisk.Low, RequiresElevation: true, Reversible: false, FixPlatforms.Windows),
        new(SetPublicDns, "Switch to faster, reliable website lookups",
            "Website addresses are slow to look up or fail, which makes the whole internet feel slow.",
            "Points this computer at Cloudflare's public DNS (1.1.1.1). The old setting is saved so it can be undone.",
            FixRisk.Medium, RequiresElevation: true, Reversible: true, FixPlatforms.Windows),
        new(RestoreDns, "Undo the DNS change",
            "A previous DNS change needs to be reversed.",
            "Puts back the DNS setting that was saved before the change.",
            FixRisk.Medium, RequiresElevation: true, Reversible: false, FixPlatforms.Windows),
        new(ClearTempFiles, "Free up space from temporary files",
            "The computer is low on disk space or slow to start programs.",
            "Deletes this account's temporary files that are more than 7 days old. Documents are never touched.",
            FixRisk.Low, RequiresElevation: false, Reversible: false, FixPlatforms.All),
    ];

    private static readonly Dictionary<string, FixDefinition> ById = All.ToDictionary(f => f.Id, StringComparer.Ordinal);

    public static FixDefinition? Find(string? id) => id is not null && ById.TryGetValue(id, out var f) ? f : null;

    /// <summary>Fixes that a user may request directly (the undo fix is only created by the platform from saved rollback data).</summary>
    public static IEnumerable<FixDefinition> Requestable => All.Where(f => f.Id != RestoreDns);

    /// <summary>The fix id to use on a given operating system (DNS cache flushing differs between Windows and Unix).</summary>
    public static string ForPlatform(string id, FixPlatforms platform) =>
        id == FlushDns && platform != FixPlatforms.Windows ? FlushDns + "-unix" : id;

    public static FixPlatforms ParsePlatform(string? os)
    {
        if (string.IsNullOrWhiteSpace(os)) return FixPlatforms.None;
        if (os.Contains("windows", StringComparison.OrdinalIgnoreCase)) return FixPlatforms.Windows;
        if (os.Contains("darwin", StringComparison.OrdinalIgnoreCase) || os.Contains("mac", StringComparison.OrdinalIgnoreCase)) return FixPlatforms.MacOs;
        if (os.Contains("linux", StringComparison.OrdinalIgnoreCase) || os.Contains("ubuntu", StringComparison.OrdinalIgnoreCase)) return FixPlatforms.Linux;
        return FixPlatforms.None;
    }

    /// <summary>Suggests fixes for problems found by a network diagnosis or security checklist, in plain order of usefulness.</summary>
    public static IReadOnlyList<FixDefinition> SuggestFor(IEnumerable<Finding> findings, FixPlatforms platform)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var ids = new List<string>();
        foreach (var f in findings.Where(f => f.Severity >= Severity.Warning))
        {
            if (f.Title.Contains("DNS", StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(FlushDns);
                ids.Add(SetPublicDns);
            }
            else if (f.Title.Contains("No active network", StringComparison.OrdinalIgnoreCase) || f.Title.Contains("router", StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(RenewIp);
            }
            else if (f.Title.Contains("antivirus", StringComparison.OrdinalIgnoreCase) || f.Title.Contains("Endpoint protection", StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(DefenderQuickScan);
            }
            else if (f.Title.Contains("certificate", StringComparison.OrdinalIgnoreCase) && f.Detail.Contains("clock", StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(SyncClock);
            }
        }

        return [.. ids.Select(id => Find(ForPlatform(id, platform)))
            .OfType<FixDefinition>()
            .Where(f => platform == FixPlatforms.None || f.Platforms.HasFlag(platform))
            .DistinctBy(f => f.Id)];
    }
}
