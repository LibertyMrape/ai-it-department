using AiItDepartment.Core.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AiItDepartment.Api.Platform;

/// <summary>The API the office agent talks to, authenticated with the office's bearer token (no cookies, so no CSRF).</summary>
public static class AgentEndpoints
{
    public const string OfficeKey = "aiit.office";

    public static void MapAgent(this IEndpointRouteBuilder app)
    {
        var agent = app.MapGroup("/api/agent").AddEndpointFilter<AgentTokenFilter>().RequireRateLimiting("agent");

        agent.MapPost("/heartbeat", async (AgentHeartbeat hb, HttpContext ctx, MonitoringService monitoring, IOptions<MonitoringOptions> mon, CancellationToken ct) =>
        {
            var office = (Office)ctx.Items[OfficeKey]!;
            if (string.IsNullOrWhiteSpace(hb.Verdict) || hb.Verdict.Length > 20) return Results.BadRequest(new ApiError("Invalid heartbeat."));
            await monitoring.RecordHeartbeatAsync(office, hb, ctx.Connection.RemoteIpAddress?.ToString(), ct).ConfigureAwait(false);
            return Results.Ok(new AgentHeartbeatResponse(mon.Value.AgentIntervalSeconds, office.Name));
        }).WithMetadata(new RequestSizeLimit(512 * 1024));

        agent.MapGet("/jobs", async (HttpContext ctx, FixService fixes, AppDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var office = (Office)ctx.Items[OfficeKey]!;
            office.LastSeenAt ??= clock.GetUtcNow().UtcDateTime;
            return Results.Ok(await fixes.DispatchAsync(office, ct).ConfigureAwait(false));
        });

        agent.MapPost("/jobs/{id:guid}/result", async (Guid id, AgentJobResult result, HttpContext ctx, FixService fixes, CancellationToken ct) =>
        {
            var office = (Office)ctx.Items[OfficeKey]!;
            if (string.IsNullOrWhiteSpace(result.Status) || result.Message is null) return Results.BadRequest(new ApiError("Invalid result."));
            try
            {
                var job = await fixes.CompleteAsync(office, id, result, ct).ConfigureAwait(false);
                return Results.Ok(new { job.Status });
            }
            catch (FixException ex)
            {
                return Results.BadRequest(new ApiError(ex.Message));
            }
        }).WithMetadata(new RequestSizeLimit(64 * 1024));
    }
}

/// <summary>Marks an endpoint with a request body size limit (enforced by the filter below and Kestrel).</summary>
public sealed class RequestSizeLimit(long bytes) : Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata
{
    public long? MaxRequestBodySize { get; } = bytes;
}

public sealed class AgentTokenFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var header = http.Request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        if (!header.StartsWith(scheme, StringComparison.Ordinal) || header.Length > 200)
        {
            return Results.Unauthorized();
        }

        var token = header[scheme.Length..].Trim();
        if (!token.StartsWith(AgentTokens.Prefix, StringComparison.Ordinal)) return Results.Unauthorized();
        var db = http.RequestServices.GetRequiredService<AppDbContext>();
        var hash = AgentTokens.Hash(token);
        var office = await db.Offices.FirstOrDefaultAsync(o => o.TokenHash == hash && o.RevokedAt == null, http.RequestAborted).ConfigureAwait(false);
        if (office is null) return Results.Unauthorized();
        http.Items[AgentEndpoints.OfficeKey] = office;
        return await next(context).ConfigureAwait(false);
    }
}

/// <summary>The provider's own console: every client practice at a glance, and subscription status.</summary>
public static class AdminEndpoints
{
    public static void MapAdmin(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization().AddEndpointFilter<ValidateAntiforgery>().AddEndpointFilter<RequirePlatformAdmin>();

        admin.MapGet("/clients", async (AppDbContext db, IOptions<MonitoringOptions> mon, TimeProvider clock, CancellationToken ct) =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var offlineAfter = now.AddMinutes(-mon.Value.OfflineAfterMinutes);
            var orgs = await db.Organisations.AsNoTracking().OrderBy(o => o.Name).ToListAsync(ct).ConfigureAwait(false);
            var alerts = await db.Alerts.AsNoTracking().Where(a => a.ResolvedAt == null).GroupBy(a => a.OrganisationId)
                .Select(g => new { g.Key, total = g.Count(), critical = g.Count(a => a.Severity == AlertSeverity.Critical) }).ToListAsync(ct).ConfigureAwait(false);
            var offices = await db.Offices.AsNoTracking().Where(o => o.RevokedAt == null).GroupBy(o => o.OrganisationId)
                .Select(g => new { g.Key, total = g.Count(), offline = g.Count(o => o.LastSeenAt == null || o.LastSeenAt < offlineAfter) }).ToListAsync(ct).ConfigureAwait(false);
            var users = await db.Users.AsNoTracking().GroupBy(u => u.OrganisationId).Select(g => new { g.Key, total = g.Count() }).ToListAsync(ct).ConfigureAwait(false);
            var sites = await db.Sites.AsNoTracking().GroupBy(s => s.OrganisationId).Select(g => new { g.Key, total = g.Count(), worst = g.Min(s => s.LastScore) }).ToListAsync(ct).ConfigureAwait(false);
            return Results.Ok(orgs.Select(o =>
            {
                var a = alerts.FirstOrDefault(x => x.Key == o.Id);
                var of = offices.FirstOrDefault(x => x.Key == o.Id);
                var s = sites.FirstOrDefault(x => x.Key == o.Id);
                var plan = SubscriptionPlans.For(o.Plan);
                return new
                {
                    o.Id,
                    o.Name,
                    o.Sector,
                    o.StaffCount,
                    o.Plan,
                    o.RequestedPlan,
                    o.Status,
                    o.TrialEndsAt,
                    o.CreatedAt,
                    monthlyUsd = plan.MonthlyUsd,
                    users = users.FirstOrDefault(x => x.Key == o.Id)?.total ?? 0,
                    sites = s?.total ?? 0,
                    worstSiteScore = s?.worst,
                    offices = of?.total ?? 0,
                    officesOffline = of?.offline ?? 0,
                    openAlerts = a?.total ?? 0,
                    criticalAlerts = a?.critical ?? 0,
                };
            }));
        });

        admin.MapPut("/clients/{id:guid}/subscription", async (Guid id, SubscriptionUpdate req, OrgUser u, AppDbContext db, AuditLog audit, CancellationToken ct) =>
        {
            var o = await db.Organisations.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
            if (o is null) return Results.NotFound(new ApiError("Client not found."));
            if (req.Status is { } st && Enum.IsDefined(st)) o.Status = st;
            if (req.Plan is { } p && Enum.IsDefined(p))
            {
                o.Plan = p;
                if (o.RequestedPlan == p) o.RequestedPlan = null;
                if (!SubscriptionPlans.For(p).WhatsAppAlerts) o.WhatsAppAlerts = false;
            }

            if (req.TrialEndsAt is { } t) o.TrialEndsAt = DateTime.SpecifyKind(t, DateTimeKind.Utc);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(o.Id, "billing.subscription-changed", $"{o.Plan}, {o.Status} (by provider)", u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { o.Plan, o.Status, o.TrialEndsAt });
        });
    }
}
