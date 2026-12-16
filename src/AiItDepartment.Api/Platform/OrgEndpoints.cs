using System.Globalization;
using System.Text.Json;
using AiItDepartment.Api;
using AiItDepartment.Core.Fixes;
using AiItDepartment.Core.Reporting;
using AiItDepartment.Core.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AiItDepartment.Api.Platform;

/// <summary>The customer portal API. Every query is scoped to the signed-in person's own organisation.</summary>
public static class OrgEndpoints
{
    private static readonly RequireRole Approver = new(OrgRole.ItApprover);
    private static readonly RequireRole Owner = new(OrgRole.Owner);

    public static void MapOrg(this IEndpointRouteBuilder app)
    {
        var org = app.MapGroup("/api/org").RequireAuthorization().AddEndpointFilter<ValidateAntiforgery>().RequireRateLimiting("portal");

        MapProfile(org);
        MapSites(org);
        MapOffices(org);
        MapChecksAndAlerts(org);
        MapFixes(org);
        MapHelp(org);
        MapTeam(org);
        MapAccount(org);
    }

    private static DateTime Now(TimeProvider clock) => clock.GetUtcNow().UtcDateTime;

    private static void MapProfile(RouteGroupBuilder org)
    {
        org.MapGet("/me", (OrgUser u, LlmHolder llm) => Results.Ok(new
        {
            id = u.Id,
            name = u.Name,
            email = u.User.Email,
            role = u.Role,
            isApprover = u.IsApprover,
            isPlatformAdmin = u.IsPlatformAdmin,
            organisation = new { id = u.OrgId, name = u.Organisation.Name, plan = u.Organisation.Plan, status = u.Organisation.Status, trialEndsAt = u.Organisation.TrialEndsAt, isDemo = u.Organisation.IsDemo },
            ai = new { enabled = llm.Enabled, model = llm.Model },
        }));

        org.MapGet("/profile", (OrgUser u, FieldProtector fields, HttpContext ctx) =>
        {
            var o = u.Organisation;
            return Results.Ok(new
            {
                o.Name,
                o.Sector,
                o.StaffCount,
                alertEmail = fields.Unprotect(o.AlertEmailProtected),
                alertWhatsApp = u.IsApprover ? fields.Unprotect(o.AlertWhatsAppProtected) : WhatsAppAlertChannel.Mask(fields.Unprotect(o.AlertWhatsAppProtected)),
                o.EmailAlerts,
                o.WhatsAppAlerts,
                whatsAppIncluded = SubscriptionPlans.For(o.Plan).WhatsAppAlerts,
                o.RestrictStaffToPremises,
                o.RestrictApproversToPremises,
                o.AllowedNetworks,
                o.RepeatThreshold,
                o.RepeatWindowMinutes,
                yourAddress = ctx.Connection.RemoteIpAddress?.ToString(),
            });
        });

        org.MapPut("/profile", async (ProfileUpdate req, OrgUser u, AppDbContext db, FieldProtector fields, AuditLog audit, HttpContext ctx, CancellationToken ct) =>
        {
            var error = Validate.Name(req.Name, "Practice name");
            if (error is not null) return Results.BadRequest(new ApiError(error));
            if (!string.IsNullOrWhiteSpace(req.AlertEmail) && Validate.Email(req.AlertEmail) is { } e) return Results.BadRequest(new ApiError(e));
            string? whatsapp = null;
            if (!string.IsNullOrWhiteSpace(req.AlertWhatsApp))
            {
                whatsapp = WhatsAppAlertChannel.NormaliseNumber(req.AlertWhatsApp);
                if (whatsapp is null) return Results.BadRequest(new ApiError("Enter the WhatsApp number in international format, for example +263 77 123 4567."));
            }

            PremisesNetwork.Parse(req.AllowedNetworks, out var invalid);
            if (invalid.Count > 0) return Results.BadRequest(new ApiError($"These are not valid network addresses: {string.Join(", ", invalid.Take(5))}"));
            if ((req.RestrictStaffToPremises || req.RestrictApproversToPremises) && string.IsNullOrWhiteSpace(req.AllowedNetworks))
            {
                return Results.BadRequest(new ApiError("Add the office network address before limiting sign-ins to the premises."));
            }

            if (req.RepeatThreshold is < 2 or > 50 || req.RepeatWindowMinutes is < 5 or > 1440)
            {
                return Results.BadRequest(new ApiError("Repeated-request flagging must be 2 to 50 requests within 5 to 1440 minutes."));
            }

            var o = await db.Organisations.FirstAsync(x => x.Id == u.OrgId, ct).ConfigureAwait(false);
            o.Name = req.Name.Trim();
            o.Sector = Validate.Trim(req.Sector, 80) ?? string.Empty;
            o.StaffCount = Math.Clamp(req.StaffCount ?? o.StaffCount, 0, 5000);
            o.AlertEmailProtected = fields.Protect(req.AlertEmail?.Trim());
            if (req.AlertWhatsApp is null || !req.AlertWhatsApp.Contains('*', StringComparison.Ordinal)) o.AlertWhatsAppProtected = fields.Protect(whatsapp);
            o.EmailAlerts = req.EmailAlerts;
            o.WhatsAppAlerts = req.WhatsAppAlerts && SubscriptionPlans.For(o.Plan).WhatsAppAlerts;
            o.RestrictStaffToPremises = req.RestrictStaffToPremises;
            o.RestrictApproversToPremises = req.RestrictApproversToPremises;
            o.AllowedNetworks = string.Join(", ", PremisesNetwork.Parse(req.AllowedNetworks, out _).Select(n => n.ToString()));
            o.RepeatThreshold = req.RepeatThreshold;
            o.RepeatWindowMinutes = req.RepeatWindowMinutes;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "org.settings-changed",
                $"Premises only: staff {o.RestrictStaffToPremises}, approvers {o.RestrictApproversToPremises}; networks: {o.AllowedNetworks}; alerts email {o.EmailAlerts}, WhatsApp {o.WhatsAppAlerts}",
                u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).AddEndpointFilter(Owner);

        org.MapGet("/dashboard", async (OrgUser u, AppDbContext db, IOptions<MonitoringOptions> mon, TimeProvider clock, CancellationToken ct) =>
        {
            var id = u.OrgId;
            var now = Now(clock);
            var since = now.AddDays(-30);
            var sites = await db.Sites.AsNoTracking().Where(s => s.OrganisationId == id).OrderBy(s => s.Domain).ToListAsync(ct).ConfigureAwait(false);
            var offices = await db.Offices.AsNoTracking().Where(o => o.OrganisationId == id && o.RevokedAt == null).OrderBy(o => o.Name).ToListAsync(ct).ConfigureAwait(false);
            // Alerts can name colleagues (failed sign-ins, repeated requests), so only approvers see them.
            var alerts = await db.Alerts.AsNoTracking().Where(a => a.OrganisationId == id && a.ResolvedAt == null && u.IsApprover).OrderByDescending(a => a.Severity).ThenByDescending(a => a.CreatedAt).Take(10).ToListAsync(ct).ConfigureAwait(false);
            var pending = await db.FixJobs.CountAsync(f => f.OrganisationId == id && f.Status == FixJobStatus.AwaitingApproval, ct).ConfigureAwait(false);
            var openHelp = await db.HelpRequests.CountAsync(h => h.OrganisationId == id && h.Status == HelpStatus.Open && (u.IsApprover || h.UserId == u.Id), ct).ConfigureAwait(false);
            var suspicious = u.IsApprover ? await db.HelpRequests.CountAsync(h => h.OrganisationId == id && h.Suspicious && h.CreatedAt >= since, ct).ConfigureAwait(false) : 0;
            var trend = await db.CheckRuns.AsNoTracking().Where(r => r.OrganisationId == id && r.CreatedAt >= since && r.Score != null)
                .Select(r => new { r.Kind, r.Score, r.CreatedAt }).ToListAsync(ct).ConfigureAwait(false);
            var compliance = await db.Compliance.AsNoTracking().Where(c => c.OrganisationId == id).ToListAsync(ct).ConfigureAwait(false);
            var offlineAfter = TimeSpan.FromMinutes(mon.Value.OfflineAfterMinutes);
            return Results.Ok(new
            {
                sites = sites.Select(s => new { s.Id, s.Domain, s.LastGrade, s.LastScore, s.LastScanAt }),
                offices = offices.Select(o => new { o.Id, o.Name, o.LastVerdict, o.LastSeenAt, online = o.LastSeenAt is { } t && now - t < offlineAfter }),
                openAlerts = alerts.Select(a => new { a.Id, a.Severity, a.Title, a.CreatedAt }),
                openAlertCount = await db.Alerts.CountAsync(a => a.OrganisationId == id && a.ResolvedAt == null && u.IsApprover, ct).ConfigureAwait(false),
                pendingApprovals = pending,
                openHelpRequests = openHelp,
                suspiciousRequests30d = suspicious,
                trend = trend.GroupBy(r => (r.CreatedAt.Date, r.Kind)).OrderBy(g => g.Key.Date)
                    .Select(g => new { date = g.Key.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), kind = g.Key.Kind, score = Math.Round(g.Average(x => x.Score!.Value), 1) }),
                compliance = new[] { ComplianceFrameworks.Security, ComplianceFrameworks.DataProtection }.Select(fw =>
                {
                    var state = compliance.FirstOrDefault(c => c.Framework == fw);
                    var r = state is null ? null : ChecklistScoring.Score(ComplianceFrameworks.Items(fw)!, ComplianceFrameworks.Answers(state));
                    return new { framework = fw, percent = r?.Percent, grade = r?.Grade, updatedAt = state?.UpdatedAt };
                }),
            });
        });

        org.MapGet("/billing", (OrgUser u) => Results.Ok(new
        {
            current = SubscriptionPlans.For(u.Organisation.Plan),
            requested = u.Organisation.RequestedPlan,
            status = u.Organisation.Status,
            trialEndsAt = u.Organisation.TrialEndsAt,
            setupFeeUsd = SubscriptionPlans.SetupFeeUsd,
            plans = SubscriptionPlans.All,
            note = SubscriptionPlans.BillingNote,
        }));

        org.MapPost("/billing/request-plan", async (PlanChangeRequest req, OrgUser u, AppDbContext db, AuditLog audit, CancellationToken ct) =>
        {
            if (!Enum.IsDefined(req.Plan)) return Results.BadRequest(new ApiError("Unknown plan."));
            var o = await db.Organisations.FirstAsync(x => x.Id == u.OrgId, ct).ConfigureAwait(false);
            o.RequestedPlan = req.Plan == o.Plan ? null : req.Plan;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "billing.plan-requested", req.Plan.ToString(), u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { requested = o.RequestedPlan, note = SubscriptionPlans.BillingNote });
        }).AddEndpointFilter(Owner);
    }

    private static void MapSites(RouteGroupBuilder org)
    {
        org.MapGet("/sites", async (OrgUser u, AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Sites.AsNoTracking().Where(s => s.OrganisationId == u.OrgId).OrderBy(s => s.Domain).ToListAsync(ct).ConfigureAwait(false)));

        org.MapPost("/sites", async (SiteRequest req, OrgUser u, AppDbContext db, IHostGuard guard, AuditLog audit, TimeProvider clock, CancellationToken ct) =>
        {
            var domain = SecurityAnalyzer.NormaliseDomain(req.Domain);
            if (domain is null) return Results.BadRequest(new ApiError($"'{req.Domain}' is not a valid website address."));
            if (!Enum.IsDefined(req.Frequency)) return Results.BadRequest(new ApiError("Unknown frequency."));
            var limit = SubscriptionPlans.For(u.Organisation.Plan).MaxSites;
            if (await db.Sites.CountAsync(s => s.OrganisationId == u.OrgId, ct).ConfigureAwait(false) >= limit)
            {
                return Results.BadRequest(new ApiError($"Your plan includes {limit} website(s). Ask for a bigger plan under Billing."));
            }

            if (await db.Sites.AnyAsync(s => s.OrganisationId == u.OrgId && s.Domain == domain, ct).ConfigureAwait(false))
            {
                return Results.Conflict(new ApiError("That website is already monitored."));
            }

            if (!await guard.IsAllowedAsync(domain, ct).ConfigureAwait(false)) return Results.BadRequest(new ApiError(SecurityScanService.NotPublicMessage));
            var site = new MonitoredSite { OrganisationId = u.OrgId, Domain = domain, Frequency = req.Frequency, NextScanAt = Now(clock), CreatedAt = Now(clock) };
            db.Sites.Add(site);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "site.added", domain, u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(site);
        }).AddEndpointFilter(Approver);

        org.MapDelete("/sites/{id:guid}", async (Guid id, OrgUser u, AppDbContext db, AlertService alerts, AuditLog audit, CancellationToken ct) =>
        {
            var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == id && s.OrganisationId == u.OrgId, ct).ConfigureAwait(false);
            if (site is null) return Results.NotFound(new ApiError("Website not found."));
            db.Sites.Remove(site);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await alerts.ResolveMissingAsync(u.OrgId, $"site:{id}:", [], u.Name, ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "site.removed", site.Domain, u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).AddEndpointFilter(Approver);

        org.MapPost("/sites/{id:guid}/scan", async (Guid id, OrgUser u, AppDbContext db, MonitoringService monitoring, AuditLog audit, CancellationToken ct) =>
        {
            var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == id && s.OrganisationId == u.OrgId, ct).ConfigureAwait(false);
            if (site is null) return Results.NotFound(new ApiError("Website not found."));
            try
            {
                var run = await monitoring.ScanSiteAsync(site, "manual", ct).ConfigureAwait(false);
                await audit.WriteAsync(u.OrgId, "site.scanned", $"{site.Domain}: {run.Grade}", u.Id, u.Name, ct).ConfigureAwait(false);
                return Results.Ok(new { run.Id, run.Score, run.Grade, run.Summary });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new ApiError(ex.UserMessage()));
            }
        }).AddEndpointFilter(Approver).RequireRateLimiting("probes");

        org.MapGet("/sites/{id:guid}/history", async (Guid id, OrgUser u, AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.CheckRuns.AsNoTracking().Where(r => r.OrganisationId == u.OrgId && r.SiteId == id).OrderByDescending(r => r.CreatedAt).Take(90)
                .Select(r => new { r.Id, r.Score, r.Grade, r.Summary, r.Source, r.CreatedAt }).ToListAsync(ct).ConfigureAwait(false)));
    }

    private static void MapOffices(RouteGroupBuilder org)
    {
        org.MapGet("/offices", async (OrgUser u, AppDbContext db, IOptions<MonitoringOptions> mon, TimeProvider clock, CancellationToken ct) =>
        {
            var now = Now(clock);
            var offices = await db.Offices.AsNoTracking().Where(o => o.OrganisationId == u.OrgId && o.RevokedAt == null).OrderBy(o => o.Name).ToListAsync(ct).ConfigureAwait(false);
            var result = new List<object>();
            foreach (var o in offices)
            {
                var last = await db.CheckRuns.AsNoTracking().Where(r => r.OfficeId == o.Id).OrderByDescending(r => r.CreatedAt).Select(r => new { r.Id, r.ReportJson, r.Summary }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
                var report = last is null || last.ReportJson.Length == 0 ? null : ReportJson.Deserialize(last.ReportJson);
                var platform = FixCatalogue.ParsePlatform(o.Os);
                var supported = o.SupportedFixes.Split(',', StringSplitOptions.RemoveEmptyEntries);
                var suggested = report is null ? [] : FixCatalogue.SuggestFor(report.AllFindings, platform).Where(f => supported.Contains(f.Id)).Select(f => f.Id).ToList();
                result.Add(new
                {
                    o.Id,
                    o.Name,
                    o.TokenHint,
                    o.ExpectedDownMbps,
                    o.LastSeenAt,
                    o.LastVerdict,
                    o.Hostname,
                    o.Os,
                    o.AgentVersion,
                    o.LastPublicIp,
                    online = o.LastSeenAt is { } t && now - t < TimeSpan.FromMinutes(mon.Value.OfflineAfterMinutes),
                    supportedFixes = supported,
                    suggestedFixes = suggested,
                    lastSummary = last?.Summary,
                    lastCheckId = last?.Id,
                });
            }

            return Results.Ok(result);
        });

        org.MapPost("/offices", async (OfficeRequest req, OrgUser u, AppDbContext db, AuditLog audit, IOptions<PlatformOptions> platform, TimeProvider clock, CancellationToken ct) =>
        {
            var error = Validate.Name(req.Name, "Office name");
            if (error is not null) return Results.BadRequest(new ApiError(error));
            if (req.ExpectedDownMbps is < 0.1 or > 100_000) return Results.BadRequest(new ApiError("Expected speed must be between 0.1 and 100000 Mbps."));
            var limit = SubscriptionPlans.For(u.Organisation.Plan).MaxOffices;
            if (await db.Offices.CountAsync(o => o.OrganisationId == u.OrgId && o.RevokedAt == null, ct).ConfigureAwait(false) >= limit)
            {
                return Results.BadRequest(new ApiError($"Your plan includes {limit} office(s). Ask for a bigger plan under Billing."));
            }

            var token = AgentTokens.Create();
            var office = new Office { OrganisationId = u.OrgId, Name = req.Name.Trim(), ExpectedDownMbps = req.ExpectedDownMbps, TokenHash = AgentTokens.Hash(token), TokenHint = AgentTokens.Hint(token), CreatedAt = Now(clock) };
            db.Offices.Add(office);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "office.added", office.Name, u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(OfficeTokenResponse(office, token, platform.Value.PublicUrl));
        }).AddEndpointFilter(Approver);

        org.MapPost("/offices/{id:guid}/rotate-token", async (Guid id, OrgUser u, AppDbContext db, AuditLog audit, IOptions<PlatformOptions> platform, CancellationToken ct) =>
        {
            var office = await db.Offices.FirstOrDefaultAsync(o => o.Id == id && o.OrganisationId == u.OrgId && o.RevokedAt == null, ct).ConfigureAwait(false);
            if (office is null) return Results.NotFound(new ApiError("Office not found."));
            var token = AgentTokens.Create();
            office.TokenHash = AgentTokens.Hash(token);
            office.TokenHint = AgentTokens.Hint(token);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "office.token-rotated", office.Name, u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(OfficeTokenResponse(office, token, platform.Value.PublicUrl));
        }).AddEndpointFilter(Approver);

        org.MapDelete("/offices/{id:guid}", async (Guid id, OrgUser u, AppDbContext db, AlertService alerts, AuditLog audit, TimeProvider clock, CancellationToken ct) =>
        {
            var office = await db.Offices.FirstOrDefaultAsync(o => o.Id == id && o.OrganisationId == u.OrgId && o.RevokedAt == null, ct).ConfigureAwait(false);
            if (office is null) return Results.NotFound(new ApiError("Office not found."));
            office.RevokedAt = Now(clock);
            office.TokenHash = $"revoked:{office.Id}";
            await db.FixJobs.Where(f => f.OfficeId == id && (f.Status == FixJobStatus.AwaitingApproval || f.Status == FixJobStatus.Queued))
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, FixJobStatus.Cancelled), ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await alerts.ResolveMissingAsync(u.OrgId, $"office:{id}:", [], u.Name, ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "office.removed", office.Name, u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).AddEndpointFilter(Approver);

        org.MapGet("/offices/{id:guid}/history", async (Guid id, OrgUser u, AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.CheckRuns.AsNoTracking().Where(r => r.OrganisationId == u.OrgId && r.OfficeId == id).OrderByDescending(r => r.CreatedAt).Take(200)
                .Select(r => new { r.Id, r.Verdict, r.Score, r.DownloadMbps, r.Summary, r.CreatedAt }).ToListAsync(ct).ConfigureAwait(false)));
    }

    private static object OfficeTokenResponse(Office office, string token, string publicUrl) => new
    {
        office.Id,
        office.Name,
        token,
        tokenNote = "Copy this now. It is shown only once and is stored only as a fingerprint. Anyone with it can report as this office, so keep it private.",
        installWindows = $"$env:AIIT_AGENT_TOKEN = '{token}'; aiit agent --server {publicUrl}",
        installLinux = $"AIIT_AGENT_TOKEN='{token}' aiit agent --server {publicUrl}",
        serviceNote = "For fixes that need admin rights, your IT admin installs the agent once as a Windows service with --allow-elevated-fixes. Staff never need an admin password.",
    };

    private static void MapChecksAndAlerts(RouteGroupBuilder org)
    {
        org.MapGet("/checks", async (OrgUser u, AppDbContext db, CheckKind? kind, int? limit, CancellationToken ct) =>
        {
            var q = db.CheckRuns.AsNoTracking().Where(r => r.OrganisationId == u.OrgId);
            if (kind is { } k) q = q.Where(r => r.Kind == k);
            return Results.Ok(await q.OrderByDescending(r => r.CreatedAt).Take(Math.Clamp(limit ?? 50, 1, 500))
                .Select(r => new { r.Id, r.Kind, r.Subject, r.Score, r.Grade, r.Verdict, r.DownloadMbps, r.Summary, r.Source, r.CreatedAt, hasReport = r.ReportJson != "" })
                .ToListAsync(ct).ConfigureAwait(false));
        });

        org.MapGet("/checks/{id:guid}/report", async (Guid id, string? format, OrgUser u, AppDbContext db, CancellationToken ct) =>
        {
            var run = await db.CheckRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.OrganisationId == u.OrgId, ct).ConfigureAwait(false);
            var report = run is null || run.ReportJson.Length == 0 ? null : ReportJson.Deserialize(run.ReportJson);
            return report is null ? Results.NotFound(new ApiError("Report not found.")) : RenderReport(report, format);
        });

        org.MapGet("/alerts", async (OrgUser u, AppDbContext db, bool? open, CancellationToken ct) =>
        {
            var q = db.Alerts.AsNoTracking().Where(a => a.OrganisationId == u.OrgId);
            if (open != false) q = q.Where(a => a.ResolvedAt == null);
            return Results.Ok(await q.OrderByDescending(a => a.CreatedAt).Take(200).ToListAsync(ct).ConfigureAwait(false));
        }).AddEndpointFilter(Approver);

        // Lets an approver check that email and WhatsApp alerts arrive, before switching them on.
        org.MapPost("/alerts/test", async (OrgUser u, IEnumerable<IAlertChannel> channels, AuditLog audit, CancellationToken ct) =>
        {
            var results = new List<ChannelSendResult>();
            foreach (var channel in channels)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                try
                {
                    results.Add(await channel.SendTestAsync(u.Organisation, timeout.Token).ConfigureAwait(false));
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    results.Add(new ChannelSendResult(channel.Name, channel.IsConfigured, false, "Timed out."));
                }
            }

            await audit.WriteAsync(u.OrgId, "alert.test", string.Join("; ", results.Select(r => $"{r.Channel}: {(r.Sent ? "sent" : "not sent")}")), u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(results);
        }).AddEndpointFilter(Approver).RequireRateLimiting("help");

        org.MapPost("/alerts/{id:guid}/resolve", async (Guid id, OrgUser u, AppDbContext db, AuditLog audit, TimeProvider clock, CancellationToken ct) =>
        {
            var alert = await db.Alerts.FirstOrDefaultAsync(a => a.Id == id && a.OrganisationId == u.OrgId, ct).ConfigureAwait(false);
            if (alert is null) return Results.NotFound(new ApiError("Alert not found."));
            alert.ResolvedAt ??= Now(clock);
            alert.ResolvedBy ??= u.Name;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "alert.resolved", alert.Title, u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).AddEndpointFilter(Approver);

        org.MapGet("/compliance/{framework}", async (string framework, OrgUser u, AppDbContext db, CancellationToken ct) =>
        {
            var items = ComplianceFrameworks.Items(framework);
            if (items is null) return Results.NotFound(new ApiError("Unknown checklist."));
            var state = await db.Compliance.AsNoTracking().FirstOrDefaultAsync(c => c.OrganisationId == u.OrgId && c.Framework == framework, ct).ConfigureAwait(false);
            var answers = ComplianceFrameworks.Answers(state);
            var result = ChecklistScoring.Score(items, answers);
            return Results.Ok(new { items, answers, result.Percent, result.Grade, updatedAt = state?.UpdatedAt, updatedBy = state?.UpdatedBy });
        });

        org.MapPut("/compliance/{framework}", async (string framework, ComplianceUpdate req, OrgUser u, AppDbContext db, AuditLog audit, TimeProvider clock, CancellationToken ct) =>
        {
            var items = ComplianceFrameworks.Items(framework);
            if (items is null) return Results.NotFound(new ApiError("Unknown checklist."));
            var answers = (req.Answers ?? []).Where(a => items.Any(i => i.Id == a.Key)).ToDictionary(a => a.Key, a => a.Value);
            var state = await db.Compliance.FirstOrDefaultAsync(c => c.OrganisationId == u.OrgId && c.Framework == framework, ct).ConfigureAwait(false);
            if (state is null)
            {
                state = new ComplianceState { OrganisationId = u.OrgId, Framework = framework };
                db.Compliance.Add(state);
            }

            state.AnswersJson = JsonSerializer.Serialize(answers);
            state.UpdatedAt = Now(clock);
            state.UpdatedBy = u.Name;
            var result = ChecklistScoring.Score(items, answers);
            var report = framework == ComplianceFrameworks.Security ? result.ToReport() : AiItDepartment.Core.Compliance.DataProtectionChecklist.ToReport(result);
            var run = new CheckRun
            {
                OrganisationId = u.OrgId,
                Kind = framework == ComplianceFrameworks.Security ? CheckKind.SecurityChecklist : CheckKind.DataProtection,
                Subject = report.Title,
                Score = result.Percent,
                Grade = result.Grade,
                Summary = report.Summary,
                ReportJson = ReportJson.Serialize(report),
                Source = "manual",
                CreatedAt = Now(clock),
            };
            db.CheckRuns.Add(run);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "compliance.updated", $"{framework}: {result.Percent:0}%", u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { result.Percent, result.Grade, checkId = run.Id });
        }).AddEndpointFilter(Approver);

        org.MapGet("/reports/quarterly", async (int? year, int? quarter, string? format, OrgUser u, QuarterlyReportService reports, AuditLog audit, CancellationToken ct) =>
        {
            var report = await reports.BuildAsync(u.OrgId, year, quarter, ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "report.quarterly", report.Title, u.Id, u.Name, ct).ConfigureAwait(false);
            return format is null ? Results.Ok(report) : RenderReport(report, format);
        }).AddEndpointFilter(Approver);

        org.MapGet("/audit", async (OrgUser u, AppDbContext db, string? action, int? limit, CancellationToken ct) =>
        {
            var q = db.Audit.AsNoTracking().Where(a => a.OrganisationId == u.OrgId);
            if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action.StartsWith(action));
            return Results.Ok(await q.OrderByDescending(a => a.Id).Take(Math.Clamp(limit ?? 200, 1, 1000)).ToListAsync(ct).ConfigureAwait(false));
        }).AddEndpointFilter(Approver);
    }

    private static IResult RenderReport(AgentReport report, string? format)
    {
        var html = !string.Equals(format, "md", StringComparison.OrdinalIgnoreCase);
        var content = ReportRenderer.Render(report, html ? ReportFormat.Html : ReportFormat.Markdown);
        return html
            ? Results.Content(content, "text/html; charset=utf-8")
            : Results.File(System.Text.Encoding.UTF8.GetBytes(content), "text/markdown; charset=utf-8", $"{report.Kind}-report-{report.GeneratedAt:yyyyMMdd}.md");
    }

    private static object FixView(FixJob f, string? officeName) => new
    {
        f.Id,
        f.OfficeId,
        officeName,
        f.FixId,
        title = FixService.Title(f.FixId),
        f.Status,
        f.RequestedByName,
        f.Reason,
        f.DecidedByName,
        f.CreatedAt,
        f.ExpiresAt,
        f.DecidedAt,
        f.CompletedAt,
        f.ResultMessage,
        canUndo = f.Status == FixJobStatus.Succeeded && f.RollbackProtected != null,
        f.UndoOfJobId,
    };

    private static void MapFixes(RouteGroupBuilder org)
    {
        org.MapGet("/fixes/catalogue", () => Results.Ok(FixCatalogue.Requestable));

        org.MapGet("/fixes", async (OrgUser u, AppDbContext db, CancellationToken ct) =>
        {
            var offices = await db.Offices.AsNoTracking().Where(o => o.OrganisationId == u.OrgId).ToDictionaryAsync(o => o.Id, o => o.Name, ct).ConfigureAwait(false);
            var q = db.FixJobs.AsNoTracking().Where(f => f.OrganisationId == u.OrgId);
            if (!u.IsApprover) q = q.Where(f => f.RequestedById == u.Id);
            var jobs = await q.OrderByDescending(f => f.CreatedAt).Take(200).ToListAsync(ct).ConfigureAwait(false);
            return Results.Ok(jobs.Select(f => FixView(f, offices.GetValueOrDefault(f.OfficeId))));
        });

        org.MapPost("/fixes", (FixRequestBody req, OrgUser u, FixService fixes, CancellationToken ct) =>
            Run(async () => FixView(await fixes.RequestAsync(u, req.OfficeId, req.FixId, req.Reason, ct).ConfigureAwait(false), null)));
        org.MapPost("/fixes/{id:guid}/approve", (Guid id, OrgUser u, FixService fixes, CancellationToken ct) =>
            Run(async () => FixView(await fixes.DecideAsync(u, id, approve: true, ct).ConfigureAwait(false), null))).AddEndpointFilter(Approver);
        org.MapPost("/fixes/{id:guid}/reject", (Guid id, OrgUser u, FixService fixes, CancellationToken ct) =>
            Run(async () => FixView(await fixes.DecideAsync(u, id, approve: false, ct).ConfigureAwait(false), null))).AddEndpointFilter(Approver);
        org.MapPost("/fixes/{id:guid}/cancel", (Guid id, OrgUser u, FixService fixes, CancellationToken ct) =>
            Run(async () => FixView(await fixes.CancelAsync(u, id, ct).ConfigureAwait(false), null)));
        org.MapPost("/fixes/{id:guid}/undo", (Guid id, OrgUser u, FixService fixes, CancellationToken ct) =>
            Run(async () => FixView(await fixes.UndoAsync(u, id, ct).ConfigureAwait(false), null))).AddEndpointFilter(Approver);
    }

    private static async Task<IResult> Run(Func<Task<object>> action)
    {
        try
        {
            return Results.Ok(await action().ConfigureAwait(false));
        }
        catch (FixException ex)
        {
            return Results.BadRequest(new ApiError(ex.Message));
        }
        catch (HelpException ex)
        {
            return Results.BadRequest(new ApiError(ex.Message));
        }
    }

    private static object HelpView(HelpRequest h, bool approver) => new
    {
        h.Id,
        h.UserName,
        h.OfficeId,
        h.Topic,
        topicName = HelpTopics.Find(h.Topic).Name,
        h.Message,
        h.AutoReply,
        h.AiAnswered,
        suggestedFixes = h.SuggestedFixes.Split(',', StringSplitOptions.RemoveEmptyEntries),
        h.Status,
        suspicious = approver && h.Suspicious,
        h.Response,
        h.RespondedByName,
        h.CreatedAt,
        h.ClosedAt,
    };

    private static void MapHelp(RouteGroupBuilder org)
    {
        org.MapGet("/help", async (OrgUser u, AppDbContext db, bool? suspicious, CancellationToken ct) =>
        {
            var q = db.HelpRequests.AsNoTracking().Where(h => h.OrganisationId == u.OrgId);
            if (!u.IsApprover) q = q.Where(h => h.UserId == u.Id);
            if (suspicious == true && u.IsApprover) q = q.Where(h => h.Suspicious);
            var list = await q.OrderByDescending(h => h.CreatedAt).Take(200).ToListAsync(ct).ConfigureAwait(false);
            return Results.Ok(list.Select(h => HelpView(h, u.IsApprover)));
        });

        org.MapPost("/help", (HelpAskRequest req, OrgUser u, HelpdeskService help, CancellationToken ct) =>
            Run(async () => HelpView(await help.AskAsync(u, req.Message, req.OfficeId, ct).ConfigureAwait(false), approver: false)))
            .RequireRateLimiting("help");

        org.MapPost("/help/{id:guid}/respond", (Guid id, HelpRespondRequest req, OrgUser u, HelpdeskService help, CancellationToken ct) =>
            Run(async () => HelpView(await help.RespondAsync(u, id, req.Response ?? string.Empty, req.Close, ct).ConfigureAwait(false), approver: true)))
            .AddEndpointFilter(Approver);

        // The AI assistant: the same agent as the public chat page, for signed-in staff.
        org.MapGet("/assistant/status", (LlmHolder llm) => Results.Ok(new { enabled = llm.Enabled, model = llm.Model }));

        org.MapPost("/assistant", async (AssistantRequest req, OrgUser u, AiItDepartment.Core.Agent.ItAgent agent, ReportStore store, AuditLog audit, AppDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var message = (req.Message ?? string.Empty).Trim();
            if (message.Length is < 1 or > 2000) return Results.BadRequest(new ApiError("Message must be 1 to 2000 characters."));
            try
            {
                // The portal runs on a hosted server, so network questions are answered from the office agents' reports.
                var options = new AiItDepartment.Core.Agent.AgentOptions(AllowLocalNetworkTest: false, OfficeContext: await OfficeContextAsync(db, u.OrgId, clock, ct).ConfigureAwait(false));
                var res = await agent.HandleAsync(message, options, ct).ConfigureAwait(false);
                var id = res.Report is null ? null : store.Add(res.Report);
                await audit.WriteAsync(u.OrgId, "assistant.asked", res.Intent?.ToString() ?? "question", u.Id, u.Name, ct).ConfigureAwait(false);
                return Results.Ok(new { res.Reply, res.Mode, res.ToolsUsed, reportId = id, reportTitle = res.Report?.Title });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new ApiError(ex.UserMessage()));
            }
        }).RequireRateLimiting("help");
    }

    /// <summary>One line per office: its latest agent verdict, speed and summary, for the AI assistant.</summary>
    private static async Task<string?> OfficeContextAsync(AppDbContext db, Guid orgId, TimeProvider clock, CancellationToken ct)
    {
        var offices = await db.Offices.AsNoTracking().Where(o => o.OrganisationId == orgId && o.RevokedAt == null).OrderBy(o => o.Name).Take(10).ToListAsync(ct).ConfigureAwait(false);
        if (offices.Count == 0) return null;
        var now = clock.GetUtcNow().UtcDateTime;
        var lines = new List<string>();
        foreach (var o in offices)
        {
            if (o.LastSeenAt is not { } seen)
            {
                lines.Add($"- {o.Name}: the office agent has not reported yet.");
                continue;
            }

            var last = await db.CheckRuns.AsNoTracking().Where(r => r.OfficeId == o.Id).OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            var minutes = Math.Max(0, (int)(now - seen).TotalMinutes);
            var when = minutes < 1 ? "just now" : minutes < 120 ? $"{minutes} min ago" : $"{minutes / 60} h ago";
            var speed = last?.DownloadMbps is { } mbps ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $", {mbps:0.#} Mbps download") : string.Empty;
            var paid = o.ExpectedDownMbps is { } exp ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $" (pays for {exp:0.#} Mbps)") : string.Empty;
            var summary = string.IsNullOrWhiteSpace(last?.Summary) ? string.Empty : $". {last!.Summary.Trim()}";
            lines.Add($"- **{o.Name}**: {o.LastVerdict ?? "unknown"} {when}{speed}{paid}{summary}");
        }

        return string.Join('\n', lines);
    }

    private static void MapTeam(RouteGroupBuilder org)
    {
        org.MapGet("/team", async (OrgUser u, AppDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var now = clock.GetUtcNow();
            var users = await db.Users.AsNoTracking().Where(x => x.OrganisationId == u.OrgId).OrderBy(x => x.FullName).ToListAsync(ct).ConfigureAwait(false);
            return Results.Ok(users.Select(x => new { x.Id, x.FullName, x.Email, x.Role, x.CreatedAt, lockedOut = x.LockoutEnd is { } end && end > now }));
        }).AddEndpointFilter(Approver);

        org.MapPost("/team", async (TeamAddRequest req, OrgUser u, AppDbContext db, UserManager<ApplicationUser> users, AuditLog audit, TimeProvider clock, CancellationToken ct) =>
        {
            var error = Validate.Name(req.FullName, "Name") ?? Validate.Email(req.Email);
            if (error is not null) return Results.BadRequest(new ApiError(error));
            if (!Enum.IsDefined(req.Role)) return Results.BadRequest(new ApiError("Unknown role."));
            var limit = SubscriptionPlans.For(u.Organisation.Plan).MaxUsers;
            if (await db.Users.CountAsync(x => x.OrganisationId == u.OrgId, ct).ConfigureAwait(false) >= limit)
            {
                return Results.BadRequest(new ApiError($"Your plan includes {limit} users. Ask for a bigger plan under Billing."));
            }

            var temp = AgentTokens.TemporaryPassword();
            var user = new ApplicationUser { UserName = req.Email.Trim(), Email = req.Email.Trim(), FullName = req.FullName.Trim(), Role = req.Role, OrganisationId = u.OrgId, CreatedAt = Now(clock) };
            var r = await users.CreateAsync(user, temp).ConfigureAwait(false);
            if (!r.Succeeded) return Results.BadRequest(new ApiError(string.Join(" ", r.Errors.Select(e => e.Description))));
            await audit.WriteAsync(u.OrgId, "team.added", $"{user.FullName} as {user.Role}", u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { user.Id, temporaryPassword = temp, note = "Give this to the person in person or by phone. They should change it after signing in. It is not stored or shown again." });
        }).AddEndpointFilter(Owner);

        org.MapPut("/team/{id}/role", async (string id, TeamRoleRequest req, OrgUser u, AppDbContext db, AuditLog audit, CancellationToken ct) =>
        {
            if (!Enum.IsDefined(req.Role)) return Results.BadRequest(new ApiError("Unknown role."));
            if (id == u.Id) return Results.BadRequest(new ApiError("You cannot change your own role. Ask another owner."));
            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.OrganisationId == u.OrgId, ct).ConfigureAwait(false);
            if (user is null) return Results.NotFound(new ApiError("Person not found."));
            var old = user.Role;
            user.Role = req.Role;
            user.SecurityStamp = Guid.NewGuid().ToString();
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "team.role-changed", $"{user.FullName}: {old} to {req.Role}", u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).AddEndpointFilter(Owner);

        org.MapDelete("/team/{id}", async (string id, OrgUser u, AppDbContext db, AuditLog audit, CancellationToken ct) =>
        {
            if (id == u.Id) return Results.BadRequest(new ApiError("You cannot remove yourself."));
            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.OrganisationId == u.OrgId, ct).ConfigureAwait(false);
            if (user is null) return Results.NotFound(new ApiError("Person not found."));
            db.Users.Remove(user);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "team.removed", user.FullName, u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).AddEndpointFilter(Owner);

        // The professional way to handle "I forgot my password": an approver who knows the person resets it.
        // Nobody is ever asked to send a password; the temporary one is shown once to the approver.
        org.MapPost("/team/{id}/reset-password", async (string id, OrgUser u, AppDbContext db, UserManager<ApplicationUser> users, AlertService alerts, AuditLog audit, CancellationToken ct) =>
        {
            if (id == u.Id) return Results.BadRequest(new ApiError("Use Change password for your own account."));
            var user = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.OrganisationId == u.OrgId, ct).ConfigureAwait(false);
            if (user is null) return Results.NotFound(new ApiError("Person not found."));
            if (user.Role >= u.Role && u.Role != OrgRole.Owner) return Results.Json(new ApiError("Only an owner can reset another approver's or owner's password."), statusCode: 403);
            var temp = AgentTokens.TemporaryPassword();
            var token = await users.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
            var r = await users.ResetPasswordAsync(user, token, temp).ConfigureAwait(false);
            if (!r.Succeeded) return Results.BadRequest(new ApiError(string.Join(" ", r.Errors.Select(e => e.Description))));
            await users.SetLockoutEndDateAsync(user, null).ConfigureAwait(false);
            await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
            await alerts.ResolveAsync(u.OrgId, $"auth:{user.Id}:failures", u.Name, ct).ConfigureAwait(false);
            await audit.WriteAsync(u.OrgId, "team.password-reset", user.FullName, u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.Ok(new { temporaryPassword = temp, note = "Confirm it is really them (in person or on a known phone number) before handing this over. It is shown only once." });
        }).AddEndpointFilter(Approver);
    }

    private static void MapAccount(RouteGroupBuilder org)
    {
        // Data subject access / portability: everything we hold for the organisation, minus secrets.
        org.MapGet("/export", async (OrgUser u, AppDbContext db, FieldProtector fields, AuditLog audit, CancellationToken ct) =>
        {
            var id = u.OrgId;
            var o = u.Organisation;
            var export = new
            {
                exportedAt = DateTime.UtcNow,
                organisation = new { o.Id, o.Name, o.Sector, o.StaffCount, o.Plan, o.Status, o.CreatedAt, alertEmail = fields.Unprotect(o.AlertEmailProtected), alertWhatsApp = fields.Unprotect(o.AlertWhatsAppProtected), o.AllowedNetworks },
                team = await db.Users.AsNoTracking().Where(x => x.OrganisationId == id).Select(x => new { x.FullName, x.Email, x.Role, x.CreatedAt }).ToListAsync(ct).ConfigureAwait(false),
                sites = await db.Sites.AsNoTracking().Where(x => x.OrganisationId == id).ToListAsync(ct).ConfigureAwait(false),
                offices = await db.Offices.AsNoTracking().Where(x => x.OrganisationId == id).Select(x => new { x.Name, x.CreatedAt, x.LastSeenAt, x.Hostname, x.Os, x.RevokedAt }).ToListAsync(ct).ConfigureAwait(false),
                checks = await db.CheckRuns.AsNoTracking().Where(x => x.OrganisationId == id).Select(x => new { x.Kind, x.Subject, x.Score, x.Grade, x.Verdict, x.Summary, x.CreatedAt }).ToListAsync(ct).ConfigureAwait(false),
                alerts = await db.Alerts.AsNoTracking().Where(x => x.OrganisationId == id).ToListAsync(ct).ConfigureAwait(false),
                fixes = await db.FixJobs.AsNoTracking().Where(x => x.OrganisationId == id).Select(x => new { x.FixId, x.Status, x.RequestedByName, x.DecidedByName, x.CreatedAt, x.CompletedAt, x.ResultMessage }).ToListAsync(ct).ConfigureAwait(false),
                helpRequests = await db.HelpRequests.AsNoTracking().Where(x => x.OrganisationId == id).Select(x => new { x.UserName, x.Topic, x.Message, x.Response, x.Suspicious, x.CreatedAt }).ToListAsync(ct).ConfigureAwait(false),
                audit = await db.Audit.AsNoTracking().Where(x => x.OrganisationId == id).OrderBy(x => x.Id).ToListAsync(ct).ConfigureAwait(false),
            };
            await audit.WriteAsync(id, "org.exported", "Full data export", u.Id, u.Name, ct).ConfigureAwait(false);
            return Results.File(JsonSerializer.SerializeToUtf8Bytes(export, ReportJson.Options), "application/json", "vaultline-export.json");
        }).AddEndpointFilter(Owner);

        org.MapPost("/delete", async (DeleteOrganisationRequest req, OrgUser u, AppDbContext db, SignInManager<ApplicationUser> signIn, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (!string.Equals(req.ConfirmName?.Trim(), u.Organisation.Name, StringComparison.Ordinal))
            {
                return Results.BadRequest(new ApiError("Type the practice name exactly to confirm."));
            }

            var id = u.OrgId;
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await db.HelpRequests.Where(x => x.OrganisationId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.FixJobs.Where(x => x.OrganisationId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.Alerts.Where(x => x.OrganisationId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.CheckRuns.Where(x => x.OrganisationId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.Compliance.Where(x => x.OrganisationId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.Sites.Where(x => x.OrganisationId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.Offices.Where(x => x.OrganisationId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.Audit.Where(x => x.OrganisationId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.Users.Where(x => x.OrganisationId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.Organisations.Where(x => x.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            // Keep a minimal provider-side record that the deletion happened (no personal data).
            db.Audit.Add(new AuditEntry { OrganisationId = null, Actor = "system", Action = "org.deleted", Detail = $"Organisation {id} deleted by its owner" });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            await signIn.SignOutAsync().ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).AddEndpointFilter(Owner);
    }
}
