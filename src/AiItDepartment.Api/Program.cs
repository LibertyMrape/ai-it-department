using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using AiItDepartment.Api;
using AiItDepartment.Api.Platform;
using AiItDepartment.Core.Agent;
using AiItDepartment.Core.Network;
using AiItDepartment.Core.Reporting;
using AiItDepartment.Core.Security;
using AiItDepartment.Core.Sizing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.Limits.MaxRequestBodySize = 1024 * 1024;
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

var diagnostics = builder.Configuration.GetSection("Diagnostics").Get<DiagnosticsOptions>() ?? new DiagnosticsOptions();
builder.Services.AddSingleton(diagnostics);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => PlanCatalogue.LoadOrDefault(builder.Configuration["PlansFile"]));
builder.Services.AddSingleton<PlanSelector>();
builder.Services.AddSingleton<INetworkProbe>(_ => new SystemNetworkProbe());
builder.Services.AddSingleton<ISecurityProbe>(_ => new SystemSecurityProbe());
// Only public internet hosts can be scanned: stops the service being used to probe private networks (SSRF).
builder.Services.AddSingleton<IHostGuard, PublicHostGuard>();
builder.Services.AddSingleton(sp => new SecurityScanService(sp.GetRequiredService<ISecurityProbe>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IHostGuard>()));
// One AI client for the chat agent and the staff help desk; null (rules only) when no AI key is set.
builder.Services.AddSingleton(sp => new LlmHolder(
    sp.GetRequiredService<IConfiguration>().GetValue("Llm:Enabled", true) ? AgentFactory.LlmFromEnvironment() : null));
builder.Services.AddSingleton<HelpdeskAi>();
builder.Services.AddSingleton(sp => AgentFactory.Create(
    sp.GetRequiredService<DiagnosticsOptions>(),
    sp.GetRequiredService<PlanCatalogue>(),
    sp.GetRequiredService<INetworkProbe>(),
    sp.GetRequiredService<ISecurityProbe>(),
    sp.GetRequiredService<LlmHolder>().Client,
    sp.GetRequiredService<IHostGuard>()));
builder.Services.AddSingleton<ReportStore>();

// ---- Customer platform: accounts, monitoring, fixes, help desk ----
var dataDir = builder.Configuration["DataDirectory"] ?? Path.Combine(builder.Environment.ContentRootPath, "data");
Directory.CreateDirectory(dataDir);
var postgres = DatabaseSetup.PostgresConnection(builder.Configuration);
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("AiItDepartment");
if (postgres is not null)
{
    // All platform times are UTC; store them as plain timestamps, as SQLite does.
    AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
    builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(postgres));
    // Sign-in encryption keys go in the database too, so nobody is signed out by a restart.
    builder.Services.Configure<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>(o => o.XmlRepository = new PostgresXmlRepository(postgres));
}
else
{
    var connection = builder.Configuration.GetConnectionString("Default") ?? $"Data Source={Path.Combine(dataDir, "aiit.db")}";
    builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(connection));
    // Encryption keys for cookies and encrypted fields live outside the repo, in the data directory (a mounted volume in production).
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")));
}

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.AddAuthorization();
builder.Services.AddIdentityCore<ApplicationUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 10;
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireLowercase = true;
        o.Password.RequireDigit = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "__Host-aiit";
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
    // An API: answer 401/403 instead of redirecting to a login page.
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
});
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));
builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = "X-CSRF-TOKEN";
    o.Cookie.Name = "__Host-aiit-csrf";
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict;
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient("whatsapp", c => c.Timeout = TimeSpan.FromSeconds(15));

builder.Services.Configure<PlatformOptions>(builder.Configuration.GetSection("Platform"));
builder.Services.Configure<MonitoringOptions>(builder.Configuration.GetSection("Monitoring"));
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
builder.Services.Configure<WhatsAppOptions>(builder.Configuration.GetSection("WhatsApp"));
builder.Services.AddSingleton<FieldProtector>();
builder.Services.AddScoped<AuditLog>();
builder.Services.AddScoped<IAlertChannel, EmailAlertChannel>();
builder.Services.AddScoped<WhatsAppAlertChannel>();
builder.Services.AddScoped<IAlertChannel>(sp => sp.GetRequiredService<WhatsAppAlertChannel>());
builder.Services.AddSingleton<WhatsAppInboundLog>();
builder.Services.AddScoped<AlertService>();
builder.Services.AddScoped<MonitoringService>();
builder.Services.AddScoped<FixService>();
builder.Services.AddScoped<HelpdeskService>();
builder.Services.AddScoped<SignInMonitor>();
builder.Services.AddScoped<QuarterlyReportService>();
builder.Services.AddHostedService<MonitoringScheduler>();

// Behind a reverse proxy (Render, Fly, nginx) the real client address arrives in X-Forwarded-For.
// It is only trusted from the proxies listed in ForwardedHeaders:KnownProxies / KnownNetworks.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Hosts such as Render pass requests through more than one internal proxy. With no fixed limit the
    // middleware walks back through X-Forwarded-For only while each hop is a trusted proxy, so the first
    // untrusted address is the client and a client cannot fake its own address.
    o.ForwardLimit = builder.Configuration.GetValue<int?>("ForwardedHeaders:ForwardLimit");
    foreach (var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
    {
        if (System.Net.IPAddress.TryParse(proxy, out var ip)) o.KnownProxies.Add(ip);
    }

    foreach (var net in builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
    {
        if (System.Net.IPNetwork.TryParse(net, out var n)) o.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(n.BaseAddress, n.PrefixLength));
    }
});

builder.Services.AddProblemDetails();
builder.Services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(365); o.IncludeSubDomains = true; });

static RateLimitPartition<string> PerIp(HttpContext ctx, int permits, TimeSpan window) =>
    RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window });

// Outbound probes are not free: keep a public demo from being used as a scanner.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("probes", ctx => PerIp(ctx, 20, TimeSpan.FromMinutes(1)));
    o.AddPolicy("auth", ctx => PerIp(ctx, builder.Configuration.GetValue("RateLimits:AuthPerMinute", 10), TimeSpan.FromMinutes(1)));
    o.AddPolicy("portal", ctx => PerIp(ctx, builder.Configuration.GetValue("RateLimits:PortalPerMinute", 300), TimeSpan.FromMinutes(1)));
    o.AddPolicy("help", ctx => PerIp(ctx, 20, TimeSpan.FromMinutes(1)));
    o.AddPolicy("webhook", ctx => PerIp(ctx, 120, TimeSpan.FromMinutes(1)));
    o.AddPolicy("agent", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Request.Headers.Authorization.ToString() is { Length: > 0 } a ? AgentTokens.Hash(a) : ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await DatabaseSetup.PrepareAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
}

app.UseForwardedHeaders();
app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.Use(async (ctx, next) =>
{
    // Practise what we preach: the same headers the security check grades.
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    h["Cross-Origin-Opener-Policy"] = "same-origin";
    if (ctx.Request.Path.StartsWithSegments("/api")) h["Cache-Control"] = "no-store";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<OrgUserMiddleware>();
app.UseAuthorization();

app.MapAuth();
app.MapOrg();
app.MapAdmin();
app.MapAgent();
app.MapWhatsAppWebhook();
// The portal is a single-page app: unknown /app/* paths load its index page.
app.MapFallbackToFile("/app/{*path:nonfile}", "app/index.html");

var api = app.MapGroup("/api");

api.MapGet("/health", (ItAgent agent) => Results.Ok(new
{
    status = "ok",
    brand = AiItDepartment.Core.Brand.Name,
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
        return TypedResults.BadRequest(new ApiError(ex.UserMessage()));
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
