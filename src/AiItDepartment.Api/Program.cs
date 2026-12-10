using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using AiItDepartment.Api;
using AiItDepartment.Core.Agent;
using AiItDepartment.Core.Network;
using AiItDepartment.Core.Reporting;
using AiItDepartment.Core.Security;
using AiItDepartment.Core.Sizing;
using Microsoft.AspNetCore.Http.HttpResults;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

var diagnostics = builder.Configuration.GetSection("Diagnostics").Get<DiagnosticsOptions>() ?? new DiagnosticsOptions();
builder.Services.AddSingleton(diagnostics);
builder.Services.AddSingleton(_ => PlanCatalogue.LoadOrDefault(builder.Configuration["PlansFile"]));
builder.Services.AddSingleton<PlanSelector>();
builder.Services.AddSingleton<INetworkProbe>(_ => new SystemNetworkProbe());
builder.Services.AddSingleton<ISecurityProbe>(_ => new SystemSecurityProbe());
builder.Services.AddSingleton(sp => new SecurityScanService(sp.GetRequiredService<ISecurityProbe>()));
builder.Services.AddSingleton(sp => AgentFactory.Create(
    sp.GetRequiredService<DiagnosticsOptions>(),
    sp.GetRequiredService<PlanCatalogue>(),
    sp.GetRequiredService<INetworkProbe>(),
    sp.GetRequiredService<ISecurityProbe>(),
    sp.GetRequiredService<IConfiguration>().GetValue("Llm:Enabled", true) ? AgentFactory.LlmFromEnvironment() : null));
builder.Services.AddSingleton<ReportStore>();

// Outbound probes are not free: keep a public demo from being used as a scanner.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("probes", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

app.Use(async (ctx, next) =>
{
    // Practise what we preach: the same headers the security check grades.
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Content-Security-Policy"] = "default-src 'self'; script-src 'self' https://cdn.tailwindcss.com; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

var api = app.MapGroup("/api");

api.MapGet("/health", (ItAgent agent) => Results.Ok(new
{
    status = "ok",
    mode = agent.LlmEnabled ? "llm" : "offline-rules",
    model = agent.LlmModel,
    version = typeof(ItAgent).Assembly.GetName().Version?.ToString(),
}));

api.MapPost("/chat", async Task<Results<Ok<ChatResponse>, BadRequest<ApiError>>> (ChatRequest req, ItAgent agent, ReportStore store, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Message) || req.Message.Length > 2000)
    {
        return TypedResults.BadRequest(new ApiError("Message must be 1–2000 characters."));
    }

    try
    {
        var res = await agent.HandleAsync(req.Message, ct);
        var id = res.Report is null ? null : store.Add(res.Report);
        return TypedResults.Ok(new ChatResponse(res.Reply, res.Intent, res.Mode, res.ToolsUsed, id, res.Report?.Title, res.PlannerReason));
    }
    catch (ArgumentException ex)
    {
        return TypedResults.BadRequest(new ApiError(ex.Message));
    }
}).RequireRateLimiting("probes");

api.MapGet("/route", (string message) => Results.Ok(new RuleBasedPlanner().Plan(message)));

api.MapPost("/diagnose", async (DiagnoseRequest? req, ItAgent agent, ReportStore store, CancellationToken ct) =>
{
    var result = await agent.Tools.RunNetworkAsync(req?.ExpectedDownMbps, ct);
    return Results.Ok(ToolResponse.From(result, store, Intent.NetworkDiagnosis));
}).RequireRateLimiting("probes");

api.MapPost("/size", (SizingQuestionnaire q, ItAgent agent, ReportStore store) =>
{
    var errors = q.Validate().ToList();
    return errors.Count > 0
        ? Results.BadRequest(new ApiError(string.Join(" ", errors)))
        : Results.Ok(ToolResponse.From(agent.Tools.Size(q), store, Intent.Sizing));
});

api.MapPost("/secure", async (SecureRequest req, ItAgent agent, ReportStore store, CancellationToken ct) =>
{
    if (SecurityAnalyzer.NormaliseDomain(req.Domain) is null)
    {
        return Results.BadRequest(new ApiError($"'{req.Domain}' is not a valid domain name."));
    }

    if (req.ScanPorts && !req.OwnershipConfirmed)
    {
        return Results.BadRequest(new ApiError(SecurityScanService.ConsentWarning));
    }

    var result = await agent.Tools.CheckSecurityAsync(req.Domain, req.ScanPorts, req.OwnershipConfirmed, ct);
    return Results.Ok(ToolResponse.From(result, store, Intent.SecurityScan));
}).RequireRateLimiting("probes");

api.MapGet("/checklist", () => Results.Ok(SecurityChecklist.Items));
api.MapPost("/checklist", (ChecklistRequest req, ReportStore store) =>
    Results.Ok(ToolResponse.From(AgentToolbox.Checklist(req.Answers ?? new Dictionary<string, bool> { ["_"] = false }), store, Intent.SecurityChecklist)));

api.MapGet("/plans", (PlanCatalogue catalogue) => Results.Ok(catalogue));

api.MapGet("/reports/{id}", (string id, string? format, bool? download, ReportStore store) =>
{
    if (!store.TryGet(id, out var report))
    {
        return Results.NotFound(new ApiError("Report not found or expired."));
    }

    var html = string.Equals(format, "html", StringComparison.OrdinalIgnoreCase);
    var content = ReportRenderer.Render(report, html ? ReportFormat.Html : ReportFormat.Markdown);
    var fileName = $"{report.Kind}-report-{report.GeneratedAt:yyyyMMdd-HHmm}.{(html ? "html" : "md")}";
    // HTML opens in the browser (printable to PDF) unless ?download=true; Markdown is always a file download.
    return html && download != true
        ? Results.Content(content, "text/html; charset=utf-8")
        : Results.File(System.Text.Encoding.UTF8.GetBytes(content), html ? "text/html; charset=utf-8" : "text/markdown; charset=utf-8", fileName);
});

app.Run();

/// <summary>Exposed for WebApplicationFactory integration tests.</summary>
public partial class Program;
