using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using AiItDepartment.Core.Network;

namespace AiItDepartment.Core.Fixes;

public enum FixOutcomeStatus
{
    Succeeded,
    Failed,
    /// <summary>The fix needs administrator rights and the agent was not installed with them. No password is ever asked for.</summary>
    NeedsElevation,
    NotSupported,
    /// <summary>The agent refused: unknown fix, bad parameters, or fixes switched off by the office's admin.</summary>
    Refused,
}

public sealed record FixOutcome(FixOutcomeStatus Status, string Message, IReadOnlyDictionary<string, string>? RollbackData = null);

public sealed record CommandResult(int ExitCode, string Output);

/// <summary>Runs a program directly (never through a shell), so arguments cannot be turned into extra commands.</summary>
public interface ICommandRunner
{
    Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct = default);
}

public sealed class ProcessCommandRunner : ICommandRunner
{
    private const int MaxOutputChars = 4000;

    public async Task<CommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in arguments)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = psi };
        var output = new StringBuilder();
        process.OutputDataReceived += (_, e) => Append(output, e.Data);
        process.ErrorDataReceived += (_, e) => Append(output, e.Data);
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new CommandResult(-1, $"Could not start {fileName}: {ex.Message}");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return new CommandResult(-1, "Timed out.");
        }

        lock (output)
        {
            return new CommandResult(process.ExitCode, output.ToString());
        }
    }

    private static void Append(StringBuilder sb, string? line)
    {
        if (line is null) return;
        lock (sb)
        {
            if (sb.Length < MaxOutputChars)
            {
                sb.AppendLine(line.Length > 500 ? line[..500] : line);
            }
        }
    }
}

/// <summary>Settings the office's own admin chooses when installing the agent.</summary>
public sealed class FixRunnerOptions
{
    /// <summary>When false (the default) the agent only runs fixes that need no administrator rights.</summary>
    public bool AllowElevatedFixes { get; set; }

    /// <summary>When false the agent only monitors and refuses every fix.</summary>
    public bool FixesEnabled { get; set; } = true;

    public string? TempDirectory { get; set; }

    public int TempFileAgeDays { get; set; } = 7;
}

/// <summary>
/// Executes allow-listed fixes on the office computer. The server only ever sends a fix id (plus rollback data
/// the agent itself produced earlier); every command line is fixed here in code.
/// </summary>
public sealed class FixRunner(ICommandRunner runner, INetworkProbe network, FixRunnerOptions options, FixPlatforms platform, bool isPrivileged, TimeProvider? clock = null)
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(2);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public static FixPlatforms CurrentPlatform =>
        OperatingSystem.IsWindows() ? FixPlatforms.Windows
        : OperatingSystem.IsMacOS() ? FixPlatforms.MacOs
        : OperatingSystem.IsLinux() ? FixPlatforms.Linux
        : FixPlatforms.None;

    public FixPlatforms Platform { get; } = platform;

    /// <summary>The fixes this agent will accept, given its platform and the admin's install choices.</summary>
    public IEnumerable<FixDefinition> Supported => FixCatalogue.All.Where(f =>
        options.FixesEnabled && f.Platforms.HasFlag(Platform) && (!f.RequiresElevation || (options.AllowElevatedFixes && isPrivileged)));

    public async Task<FixOutcome> RunAsync(string fixId, IReadOnlyDictionary<string, string>? parameters = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var fix = FixCatalogue.Find(fixId);
        if (fix is null)
        {
            return new FixOutcome(FixOutcomeStatus.Refused, "This fix is not in the approved list, so it was not run.");
        }

        if (!options.FixesEnabled)
        {
            return new FixOutcome(FixOutcomeStatus.Refused, "Fixes are switched off on this computer by your IT admin.");
        }

        if (!fix.Platforms.HasFlag(Platform))
        {
            return new FixOutcome(FixOutcomeStatus.NotSupported, "This fix does not apply to this computer's operating system.");
        }

        if (fix.RequiresElevation && (!options.AllowElevatedFixes || !isPrivileged))
        {
            return new FixOutcome(FixOutcomeStatus.NeedsElevation,
                "This fix needs administrator rights. Ask your IT admin to install the office agent as a service with admin fixes allowed. Nobody needs to share a password.");
        }

        return fix.Id switch
        {
            FixCatalogue.FlushDns => await Run("ipconfig", ["/flushdns"], "Saved website addresses cleared.", ct).ConfigureAwait(false),
            FixCatalogue.FlushDns + "-unix" when Platform == FixPlatforms.MacOs =>
                await RunAll([("dscacheutil", ["-flushcache"]), ("killall", ["-HUP", "mDNSResponder"])], "Saved website addresses cleared.", ct).ConfigureAwait(false),
            FixCatalogue.FlushDns + "-unix" => await Run("resolvectl", ["flush-caches"], "Saved website addresses cleared.", ct).ConfigureAwait(false),
            FixCatalogue.RenewIp => await Run("ipconfig", ["/renew"], "Reconnected to the router with a fresh address.", ct).ConfigureAwait(false),
            FixCatalogue.RestartPrintSpooler => await PowerShell("Restart-Service -Name Spooler -Force", "Printer queue restarted. Try printing again.", ct).ConfigureAwait(false),
            FixCatalogue.SyncClock when Platform == FixPlatforms.Windows => await Run("w32tm", ["/resync"], "Clock set from internet time.", ct).ConfigureAwait(false),
            FixCatalogue.SyncClock => await Run("timedatectl", ["set-ntp", "true"], "Automatic internet time switched on.", ct).ConfigureAwait(false),
            FixCatalogue.DefenderQuickScan => await PowerShell("Start-MpScan -ScanType QuickScan -AsJob | Out-Null", "Quick virus scan started. Defender will alert if it finds anything.", ct).ConfigureAwait(false),
            FixCatalogue.SetPublicDns => await SetPublicDnsAsync(ct).ConfigureAwait(false),
            FixCatalogue.RestoreDns => await RestoreDnsAsync(parameters, ct).ConfigureAwait(false),
            FixCatalogue.ClearTempFiles => ClearTempFiles(),
            _ => new FixOutcome(FixOutcomeStatus.NotSupported, "This fix is not available on this computer."),
        };
    }

    private async Task<FixOutcome> Run(string file, IReadOnlyList<string> args, string success, CancellationToken ct)
    {
        var r = await runner.RunAsync(file, args, CommandTimeout, ct).ConfigureAwait(false);
        return r.ExitCode == 0
            ? new FixOutcome(FixOutcomeStatus.Succeeded, success)
            : new FixOutcome(FixOutcomeStatus.Failed, $"The fix did not complete (code {r.ExitCode.ToString(CultureInfo.InvariantCulture)}). {Trim(r.Output)}");
    }

    private async Task<FixOutcome> RunAll(IReadOnlyList<(string File, string[] Args)> steps, string success, CancellationToken ct)
    {
        foreach (var (file, args) in steps)
        {
            var outcome = await Run(file, args, success, ct).ConfigureAwait(false);
            if (outcome.Status != FixOutcomeStatus.Succeeded) return outcome;
        }

        return new FixOutcome(FixOutcomeStatus.Succeeded, success);
    }

    private Task<FixOutcome> PowerShell(string script, string success, CancellationToken ct) =>
        Run("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script], success, ct);

    private InterfaceInfo? PrimaryInterface() => network.GetInterfaces().FirstOrDefault(i => i.IsUp && i.Gateways.Count > 0);

    private static string PsQuote(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private async Task<FixOutcome> SetPublicDnsAsync(CancellationToken ct)
    {
        var nic = PrimaryInterface();
        if (nic is null)
        {
            return new FixOutcome(FixOutcomeStatus.Failed, "No active network connection was found on this computer.");
        }

        var previous = nic.DnsServers.Where(s => IPAddress.TryParse(s, out _)).ToList();
        var outcome = await PowerShell(
            $"Set-DnsClientServerAddress -InterfaceAlias {PsQuote(nic.Name)} -ServerAddresses ('1.1.1.1','1.0.0.1')",
            "This computer now uses Cloudflare DNS (1.1.1.1). You can undo this from the portal.", ct).ConfigureAwait(false);
        if (outcome.Status != FixOutcomeStatus.Succeeded) return outcome;

        return outcome with
        {
            RollbackData = new Dictionary<string, string>
            {
                ["interface"] = nic.Name,
                ["servers"] = previous.Count == 0 ? "dhcp" : string.Join(',', previous),
            },
        };
    }

    private async Task<FixOutcome> RestoreDnsAsync(IReadOnlyDictionary<string, string>? p, CancellationToken ct)
    {
        if (p is null || !p.TryGetValue("interface", out var alias) || !p.TryGetValue("servers", out var servers))
        {
            return new FixOutcome(FixOutcomeStatus.Refused, "There is no saved DNS setting to restore.");
        }

        // Only accept an adapter that really exists here, and only literal IP addresses.
        if (!network.GetInterfaces().Any(i => string.Equals(i.Name, alias, StringComparison.Ordinal)))
        {
            return new FixOutcome(FixOutcomeStatus.Refused, "The network adapter from the saved setting is not on this computer.");
        }

        string script;
        if (servers == "dhcp")
        {
            script = $"Set-DnsClientServerAddress -InterfaceAlias {PsQuote(alias)} -ResetServerAddresses";
        }
        else
        {
            var parts = servers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var ips = new List<string>();
            foreach (var part in parts)
            {
                if (!IPAddress.TryParse(part, out var ip) || ips.Count >= 4)
                {
                    return new FixOutcome(FixOutcomeStatus.Refused, "The saved DNS setting is not valid, so nothing was changed.");
                }

                ips.Add(ip.ToString());
            }

            script = $"Set-DnsClientServerAddress -InterfaceAlias {PsQuote(alias)} -ServerAddresses ({string.Join(',', ips.Select(PsQuote))})";
        }

        return await PowerShell(script, "The previous DNS setting has been put back.", ct).ConfigureAwait(false);
    }

    private FixOutcome ClearTempFiles()
    {
        var root = options.TempDirectory ?? Path.GetTempPath();
        var cutoff = _clock.GetUtcNow().UtcDateTime.AddDays(-Math.Max(1, options.TempFileAgeDays));
        long freed = 0;
        var count = 0;
        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            // Never follow links out of the temp folder.
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
        };
        foreach (var path in Directory.EnumerateFiles(root, "*", enumeration))
        {
            try
            {
                var info = new FileInfo(path);
                if (info.LastWriteTimeUtc >= cutoff) continue;
                var size = info.Length;
                info.Delete();
                freed += size;
                count++;
            }
            catch (IOException)
            {
                // In use by a running program: skip it.
            }
            catch (UnauthorizedAccessException)
            {
                // Not ours to delete: skip it.
            }
        }

        return new FixOutcome(FixOutcomeStatus.Succeeded,
            string.Create(CultureInfo.InvariantCulture, $"Removed {count} old temporary file(s), freeing {freed / 1_048_576.0:0.0} MB."));
    }

    private static string Trim(string s)
    {
        s = s.Trim();
        return s.Length <= 300 ? s : s[..300] + "…";
    }
}
