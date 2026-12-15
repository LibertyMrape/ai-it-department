using AiItDepartment.Cli.Commands;
using Spectre.Console;
using Spectre.Console.Cli;
using AiItDepartment.Core;

// AIIT_RECORD_HTML=out.html records the real console output as HTML (used for README screenshots).
var recordPath = Environment.GetEnvironmentVariable("AIIT_RECORD_HTML");
if (!string.IsNullOrWhiteSpace(recordPath))
{
    AnsiConsole.Profile.Width = 100;
    AnsiConsole.Profile.Capabilities.ColorSystem = ColorSystem.TrueColor;
    AnsiConsole.Profile.Capabilities.Ansi = true;
    AnsiConsole.Record();
}

var app = new CommandApp();
app.Configure(config =>
{
    config.SetApplicationName("aiit");
    config.AddCommand<DiagnoseCommand>("diagnose")
        .WithDescription("Measure latency, packet loss, DNS and download speed, then explain what's wrong.")
        .WithExample("diagnose")
        .WithExample("diagnose", "--expected", "50", "--report", "network.html");
    config.AddCommand<SizeCommand>("size")
        .WithDescription("Estimate bandwidth for your business and recommend a plan + cloud bundle.")
        .WithExample("size")
        .WithExample("size", "--staff", "15", "--cctv", "6", "--pos", "2", "--backup-gb", "20");
    config.AddCommand<SecureCommand>("secure")
        .WithDescription("Check a domain's HTTPS certificate, security headers and SPF/DMARC records.")
        .WithExample("secure", "example.com")
        .WithExample("secure", "mybusiness.co.za", "--ports", "--i-own-this");
    config.AddCommand<ChecklistCommand>("checklist")
        .WithDescription("Score your business against a 10-point small-business security checklist.");
    config.AddCommand<PlansCommand>("plans")
        .WithDescription("Show the connectivity plans and cloud bundles catalogue.");
    config.AddCommand<AskCommand>("ask")
        .WithDescription($"Ask {Brand.Name} a question in plain English (one-shot).")
        .WithExample("ask", "\"why is our wifi so slow?\"");
    config.AddCommand<ChatCommand>("chat")
        .WithDescription($"Interactive chat with {Brand.Name}.");
    config.AddCommand<AgentCommand>("agent")
        .WithDescription("Run the office agent: checks the network every 15 minutes, reports to your portal and runs approved fixes.")
        .WithExample("agent", "--server", "https://portal.example.com")
        .WithExample("agent", "--server", "https://portal.example.com", "--allow-elevated-fixes");
});

var exitCode = await app.RunAsync(args);
if (!string.IsNullOrWhiteSpace(recordPath))
{
    await File.WriteAllTextAsync(recordPath, AnsiConsole.ExportHtml());
}

return exitCode;
