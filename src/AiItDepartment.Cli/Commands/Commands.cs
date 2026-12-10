using System.ComponentModel;
using AiItDepartment.Core.Agent;
using AiItDepartment.Core.Network;
using AiItDepartment.Core.Security;
using AiItDepartment.Core.Sizing;
using Spectre.Console;
using Spectre.Console.Cli;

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
        AnsiConsole.Write(new FigletText("AI IT Dept").Color(Color.SlateBlue1));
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
            .Header($"[bold green] AI IT Department [/][grey]({Markup.Escape(res.Mode)}{(res.Intent is null ? "" : " · " + res.Intent)})[/]")
            .RoundedBorder()
            .BorderColor(Color.SlateBlue1));
    }
}
