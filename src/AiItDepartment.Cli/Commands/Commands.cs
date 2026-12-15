using System.ComponentModel;
using AiItDepartment.Core.Agent;
using AiItDepartment.Core.Network;
using AiItDepartment.Core.Security;
using AiItDepartment.Core.Sizing;
using Spectre.Console;
using Spectre.Console.Cli;
using AiItDepartment.Core;

namespace AiItDepartment.Cli.Commands;

public class ReportSettings : CommandSettings
{
    [CommandOption("-r|--report <PATH>")]
    [Description("Save the full report (.md or .html).")]
    public string? ReportPath { get; init; }
}

public sealed class DiagnoseCommand : AsyncCommand<DiagnoseCommand.Settings>
{
    public sealed class Settings : ReportSettings
    {
        [CommandOption("--host <HOST>")]
        [Description("Host(s) to ping. Repeatable. Default: 1.1.1.1, 8.8.8.8, www.google.com")]
        public string[] Hosts { get; init; } = [];

        [CommandOption("--url <URL>")]
        [Description("File URL for the download throughput test.")]
        public string? Url { get; init; }

        [CommandOption("--no-speed")]
        [Description("Skip the download speed test.")]
        public bool NoSpeed { get; init; }

        [CommandOption("--expected <MBPS>")]
        [Description("The download speed you pay for (Mbps).")]
        public double? Expected { get; init; }

        [CommandOption("-c|--count <N>")]
        [Description("Pings per host (default 5).")]
        public int Count { get; init; } = 5;
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var options = new DiagnosticsOptions
        {
            PingHosts = [.. settings.Hosts],
            PingCount = settings.Count,
            RunThroughput = !settings.NoSpeed,
            ExpectedDownMbps = settings.Expected,
        };
        if (!string.IsNullOrWhiteSpace(settings.Url)) options.ThroughputUrl = settings.Url;

        var service = new NetworkDiagnosticsService(new SystemNetworkProbe(), options);
        NetworkDiagnosis? diagnosis = null;
        await AnsiConsole.Status().Spinner(Spinner.Known.Dots).StartAsync("Pinging hosts, timing DNS and measuring download speed…", async _ =>
        {
            diagnosis = await service.RunAsync(cancellationToken);
        });

        var report = NetworkDiagnosticsService.BuildReport(diagnosis!);
        ConsoleReport.Write(report);
        await ConsoleReport.SaveAsync(report, settings.ReportPath);
        return diagnosis!.Verdict == "Poor" ? 2 : 0;
    }
}

public sealed class SizeCommand : AsyncCommand<SizeCommand.Settings>
{
    public sealed class Settings : ReportSettings
    {
        [CommandOption("--staff <N>")] public int? Staff { get; init; }
        [CommandOption("--devices <N>")] public int? Devices { get; init; }
        [CommandOption("--calls <N>")][Description("Video calls per day.")] public int? Calls { get; init; }
        [CommandOption("--apps <N>")][Description("Cloud apps in daily use.")] public int? Apps { get; init; }
        [CommandOption("--pos <N>")][Description("POS / card terminals.")] public int? Pos { get; init; }
        [CommandOption("--cctv <N>")][Description("CCTV cameras.")] public int? Cctv { get; init; }
        [CommandOption("--cctv-cloud")][Description("Cameras record continuously to the cloud.")] public bool CctvCloud { get; init; }
        [CommandOption("--backup-gb <GB>")][Description("GB of changed data backed up off-site per day.")] public double? BackupGb { get; init; }
        [CommandOption("--no-fibre")][Description("Fibre is not available at the premises.")] public bool NoFibre { get; init; }
        [CommandOption("--plans <FILE>")][Description("Custom plans catalogue JSON.")] public string? PlansFile { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings s, CancellationToken cancellationToken)
    {
        var interactive = s.Staff is null && !Console.IsInputRedirected && AnsiConsole.Profile.Capabilities.Interactive;
        int Ask(string q, int? given, int def) => given ?? (interactive ? AnsiConsole.Prompt(new TextPrompt<int>(q).DefaultValue(def)) : def);

        if (interactive)
        {
            AnsiConsole.Write(new Rule("[bold slateblue1]Connectivity & cloud sizing questionnaire[/]").LeftJustified());
        }

        var staff = Ask("How many [green]staff[/]?", s.Staff, 5);
        var q = new SizingQuestionnaire
        {
            Staff = staff,
            Devices = Ask("How many [green]devices[/] (PCs, phones, tablets, printers)?", s.Devices, (int)Math.Ceiling(staff * 1.5)),
            VideoCallsPerDay = Ask("How many [green]video calls per day[/]?", s.Calls, Math.Max(1, staff / 2)),
            CloudApps = Ask("How many [green]cloud apps[/] (email, accounting, CRM…)?", s.Apps, 3),
            PosTerminals = Ask("How many [green]card machines / POS[/]?", s.Pos, 0),
            CctvCameras = Ask("How many [green]CCTV cameras[/]?", s.Cctv, 0),
            CctvCloudRecording = s.CctvCloud,
            BackupGbPerDay = s.BackupGb ?? (interactive ? AnsiConsole.Prompt(new TextPrompt<double>("How many [green]GB of backup per day[/]?").DefaultValue(0)) : 0),
            AvailableTechnologies = s.NoFibre ? ["LTE", "Satellite"] : [],
        };

        var errors = q.Validate().ToList();
        if (errors.Count > 0)
        {
            AnsiConsole.MarkupLine($"[red]{Markup.Escape(string.Join(" ", errors))}[/]");
            return 1;
        }

        var result = new PlanSelector(PlanCatalogue.LoadOrDefault(s.PlansFile)).Size(q);
        var report = SizingReport.Build(result);
        ConsoleReport.Write(report);
        await ConsoleReport.SaveAsync(report, s.ReportPath);
        return 0;
    }
}

public sealed class SecureCommand : AsyncCommand<SecureCommand.Settings>
{
    public sealed class Settings : ReportSettings
    {
        [CommandArgument(0, "<DOMAIN>")]
        [Description("Domain to check, e.g. example.com")]
        public string Domain { get; init; } = string.Empty;

        [CommandOption("--ports")]
        [Description("Also check common open ports (requires --i-own-this).")]
        public bool Ports { get; init; }

        [CommandOption("--i-own-this")]
        [Description("Confirm you own the host or have written permission to test it.")]
        public bool IOwnThis { get; init; }

        public override ValidationResult Validate() =>
            SecurityAnalyzer.NormaliseDomain(Domain) is null
                ? ValidationResult.Error($"'{Domain}' is not a valid domain name.")
                : ValidationResult.Success();
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings s, CancellationToken cancellationToken)
    {
        var owned = s.IOwnThis;
        if (s.Ports && !owned)
        {
            AnsiConsole.MarkupLine($"[yellow]⚖  {Markup.Escape(SecurityScanService.ConsentWarning)}[/]");
            owned = !Console.IsInputRedirected && AnsiConsole.Profile.Capabilities.Interactive &&
                    AnsiConsole.Confirm("Do you own this host or have written permission to test it?", defaultValue: false);
            if (!owned)
            {
                AnsiConsole.MarkupLine("[grey]Port checks skipped. Running passive checks only.[/]");
            }
        }

        var scanner = new SecurityScanService(new SystemSecurityProbe());
        SecurityScanResult? result = null;
        await AnsiConsole.Status().Spinner(Spinner.Known.Dots).StartAsync($"Checking {Markup.Escape(s.Domain)}…", async _ =>
        {
            result = await scanner.ScanAsync(s.Domain, new SecurityScanOptions { ScanPorts = s.Ports && owned, OwnershipConfirmed = owned }, cancellationToken);
        });

        var gradeColour = result!.Grade switch { "A" => "green", "B" => "green", "C" => "yellow", "D" => "orange1", _ => "red" };
        AnsiConsole.Write(new FigletText(result.Grade).Color(gradeColour == "green" ? Color.Green : gradeColour == "yellow" ? Color.Yellow : gradeColour == "orange1" ? Color.Orange1 : Color.Red));
        ConsoleReport.Write(result.Report);
        await ConsoleReport.SaveAsync(result.Report, s.ReportPath);
        return 0;
    }
}

public sealed class ChecklistCommand : AsyncCommand<ReportSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ReportSettings settings, CancellationToken cancellationToken)
    {
        var answers = new Dictionary<string, bool>();
        if (!Console.IsInputRedirected && AnsiConsole.Profile.Capabilities.Interactive)
        {
            var chosen = AnsiConsole.Prompt(new MultiSelectionPrompt<ChecklistItem>()
                .Title("Which of these does your business [green]already do[/]? ([grey]space to toggle, enter to confirm[/])")
                .NotRequired()
                .PageSize(12)
                .UseConverter(i => Markup.Escape(i.Question))
                .AddChoices(SecurityChecklist.Items));
            foreach (var i in chosen) answers[i.Id] = true;
        }

        var report = SecurityChecklist.Score(answers).ToReport();
        ConsoleReport.Write(report);
        await ConsoleReport.SaveAsync(report, settings.ReportPath);
        return 0;
    }
}

public sealed class PlansCommand : Command<PlansCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandOption("--plans <FILE>")] public string? PlansFile { get; init; }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var c = PlanCatalogue.LoadOrDefault(settings.PlansFile);
        var t = new Table().Border(TableBorder.Rounded).Title($"Connectivity plans ({c.Currency}/month)")
            .AddColumns("Plan", "Tech", "Down", "Up", "Cap", "Latency", "Price");
        foreach (var p in c.Connectivity.OrderBy(p => p.MonthlyPrice))
        {
            t.AddRow(Markup.Escape(p.Name), p.Technology, $"{p.DownMbps}", $"{p.UpMbps}", p.DataCapGb is null ? "uncapped" : $"{p.DataCapGb} GB", $"~{p.TypicalLatencyMs} ms", $"{p.MonthlyPrice:0}");
        }

        AnsiConsole.Write(t);
        var b = new Table().Border(TableBorder.Rounded).Title("Cloud bundles").AddColumns("Bundle", "Per user", "Base", "Storage/user", "Backup", "Max users");
        foreach (var x in c.CloudBundles)
        {
            b.AddRow(x.Name, $"{x.PricePerUser:0.##}", $"{x.BasePrice:0}", $"{x.StorageGbPerUser} GB", $"{x.BackupGb} GB", $"{x.MaxUsers}");
        }

        AnsiConsole.Write(b);
        return 0;
    }
}

public sealed class AskCommand : AsyncCommand<AskCommand.Settings>
{
    public sealed class Settings : ReportSettings
    {
        [CommandArgument(0, "<MESSAGE>")]
        public string[] Message { get; init; } = [];
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var agent = AgentFactory.Create(new DiagnosticsOptions(), PlanCatalogue.LoadDefault(), llm: AgentFactory.LlmFromEnvironment());
        var message = string.Join(' ', settings.Message);
        AgentResponse? res = null;
        await AnsiConsole.Status().StartAsync("Working on it…", async _ => res = await agent.HandleAsync(message, cancellationToken));
        ChatCommand.Print(res!);
        if (res!.Report is not null)
        {
            await ConsoleReport.SaveAsync(res.Report, settings.ReportPath);
        }

        return 0;
    }
}

public sealed class ChatCommand : AsyncCommand
{
    public override async Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        var agent = AgentFactory.Create(new DiagnosticsOptions(), PlanCatalogue.LoadDefault(), llm: AgentFactory.LlmFromEnvironment());
        AnsiConsole.Write(new FigletText(Brand.Name).Color(Color.SlateBlue1));
        AnsiConsole.MarkupLine($"[grey]Mode: {(agent.LlmEnabled ? "LLM tool-calling (" + Markup.Escape(agent.LlmModel ?? "") + ")" : "offline rule-based planner")}. Type 'exit' to quit.[/]\n");
        Print(await agent.HandleAsync("help", cancellationToken));
        while (!cancellationToken.IsCancellationRequested)
        {
            var msg = AnsiConsole.Prompt(new TextPrompt<string>("[bold slateblue1]you ›[/]").AllowEmpty());
            if (msg.Trim() is "exit" or "quit") break;
            if (string.IsNullOrWhiteSpace(msg)) continue;
            AgentResponse? res = null;
            await AnsiConsole.Status().StartAsync("Working on it…", async _ => res = await agent.HandleAsync(msg, cancellationToken));
            Print(res!);
        }

        return 0;
    }

    internal static void Print(AgentResponse res)
    {
        AnsiConsole.Write(new Panel(Markup.Escape(res.Reply.Replace("**", string.Empty, StringComparison.Ordinal)))
            .Header($"[bold green] {Markup.Escape(Brand.Name)} [/][grey]({Markup.Escape(res.Mode)}{(res.Intent is null ? "" : " · " + res.Intent)})[/]")
            .RoundedBorder()
            .BorderColor(Color.SlateBlue1));
    }
}

public sealed class AgentCommand : AsyncCommand<AgentCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandOption("--server <URL>")]
        [Description("Your portal address, for example https://portal.example.com")]
        public string? Server { get; init; }

        [CommandOption("--token-file <PATH>")]
        [Description("Read the office token from this file instead of the AIIT_AGENT_TOKEN environment variable.")]
        public string? TokenFile { get; init; }

        [CommandOption("--once")]
        [Description("Check in once, run any approved fixes, then exit.")]
        public bool Once { get; init; }

        [CommandOption("--allow-elevated-fixes")]
        [Description("Allow fixes that need administrator rights. Only works when the agent itself runs as an admin service.")]
        public bool AllowElevatedFixes { get; init; }

        [CommandOption("--no-fixes")]
        [Description("Monitor only: refuse every fix.")]
        public bool NoFixes { get; init; }

        [CommandOption("--expected <MBPS>")]
        [Description("The download speed the office pays for (Mbps).")]
        public double? Expected { get; init; }

        [CommandOption("--speed-test-hours <HOURS>")]
        [Description("Hours between download speed tests (about 10 MB each). 0 turns them off. Default 6.")]
        public double SpeedTestHours { get; init; } = 6;

        [CommandOption("--allow-http")]
        [Description("Allow a plain http:// server (local testing only).")]
        public bool AllowHttp { get; init; }

        public override ValidationResult Validate() =>
            string.IsNullOrWhiteSpace(Server) || !Uri.TryCreate(Server, UriKind.Absolute, out _)
                ? ValidationResult.Error("--server must be the full portal address, for example https://portal.example.com")
                : SpeedTestHours < 0 ? ValidationResult.Error("--speed-test-hours cannot be negative") : ValidationResult.Success();
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var token = settings.TokenFile is { } f ? (await File.ReadAllTextAsync(f, cancellationToken)).Trim() : Environment.GetEnvironmentVariable("AIIT_AGENT_TOKEN")?.Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            AnsiConsole.MarkupLine("[red]No office token.[/] Set AIIT_AGENT_TOKEN or use --token-file. The token is shown once when you add the office in the portal.");
            return 1;
        }

        var server = new Uri(settings.Server!.EndsWith('/') ? settings.Server : settings.Server + "/");
        var probe = new SystemNetworkProbe();
        var runner = new AiItDepartment.Core.Fixes.FixRunner(
            new AiItDepartment.Core.Fixes.ProcessCommandRunner(),
            probe,
            new AiItDepartment.Core.Fixes.FixRunnerOptions { AllowElevatedFixes = settings.AllowElevatedFixes, FixesEnabled = !settings.NoFixes },
            AiItDepartment.Core.Fixes.FixRunner.CurrentPlatform,
            Environment.IsPrivilegedProcess);
        using var agent = new AiItDepartment.Core.Monitoring.OfficeAgent(
            new AiItDepartment.Core.Monitoring.OfficeAgentOptions
            {
                Server = server,
                Token = token,
                AllowHttp = settings.AllowHttp,
                ExpectedDownMbps = settings.Expected,
                SpeedTestEvery = TimeSpan.FromHours(settings.SpeedTestHours),
            },
            probe,
            runner);

        if (settings.AllowElevatedFixes && !Environment.IsPrivilegedProcess)
        {
            AnsiConsole.MarkupLine("[yellow]Admin fixes were allowed, but this agent is not running with admin rights, so they stay off.[/] Ask your IT admin to install it as a service.");
        }

        AnsiConsole.MarkupLine($"Fixes this computer can run: [bold]{Markup.Escape(string.Join(", ", agent.SupportedFixes.DefaultIfEmpty("none")))}[/]");
        var nextCheck = TimeSpan.Zero;
        var failures = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var (response, diagnosis) = await agent.HeartbeatAsync(cancellationToken);
                AnsiConsole.MarkupLine($"[grey]{DateTime.Now:HH:mm}[/] {Markup.Escape(response.OfficeName)}: network [bold]{Markup.Escape(diagnosis.Verdict)}[/]");
                nextCheck = TimeSpan.FromSeconds(Math.Clamp(response.NextCheckSeconds, 60, 3600));
                failures = 0;
            }
            catch (UnauthorizedAccessException ex)
            {
                AnsiConsole.MarkupLine($"[red]{Markup.Escape(ex.Message)}[/]");
                return 3;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                failures++;
                AnsiConsole.MarkupLine($"[yellow]Could not reach the portal:[/] {Markup.Escape(ex.Message)}");
                nextCheck = TimeSpan.FromSeconds(Math.Min(900, 30 * Math.Pow(2, Math.Min(failures, 5))));
            }

            // Poll for approved fixes every 30 seconds between network checks.
            var until = DateTime.UtcNow + nextCheck;
            do
            {
                try
                {
                    foreach (var (job, outcome) in await agent.RunJobsAsync(cancellationToken))
                    {
                        AnsiConsole.MarkupLine($"Fix [bold]{Markup.Escape(job.FixId)}[/]: {Markup.Escape(outcome.Status.ToString())}. {Markup.Escape(outcome.Message)}");
                    }
                }
                catch (HttpRequestException)
                {
                    // Try again on the next poll.
                }

                if (settings.Once) return 0;
                var wait = until - DateTime.UtcNow;
                if (wait <= TimeSpan.Zero) break;
                await Task.Delay(wait < TimeSpan.FromSeconds(30) ? wait : TimeSpan.FromSeconds(30), cancellationToken);
            }
            while (true);
        }

        return 0;
    }
}
