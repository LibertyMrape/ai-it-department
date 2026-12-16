using System.Text.Json;
using AiItDepartment.Core.Fixes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AiItDepartment.Api.Platform;

/// <summary>
/// A read-only sample practice for pitches and first looks: one click signs a visitor in to it.
/// Off unless Platform:DemoEnabled is true. Visitors can browse every page and try Ask IT and the
/// AI assistant, but cannot change settings, add people, run fixes or send alerts.
/// The sample data is rebuilt every few hours so visitors never see each other's questions for long.
/// </summary>
public static class Demo
{
    public const string OrgName = "Harare Family Clinic (demo)";
    public const string Email = "demo@vaultline.invalid";
    public static readonly TimeSpan RebuildAfter = TimeSpan.FromHours(6);

    /// <summary>Changes a demo visitor may make: asking for help is the point of the demo.</summary>
    private static readonly string[] AllowedWrites = ["/api/org/help", "/api/org/assistant"];

    public const string ReadOnlyMessage = "This is a read-only demo. Create your own free account to make changes.";

    public static bool IsAllowedWrite(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) return true;
        return HttpMethods.IsPost(request.Method) && AllowedWrites.Any(p => string.Equals(request.Path.Value, p, StringComparison.OrdinalIgnoreCase));
    }

    public static void MapDemo(this RouteGroupBuilder auth)
    {
        auth.MapGet("/demo", (IOptions<PlatformOptions> platform) => Results.Ok(new { enabled = platform.Value.DemoEnabled }));

        auth.MapPost("/demo", async (AppDbContext db, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, IOptions<PlatformOptions> platform, TimeProvider clock, CancellationToken ct) =>
        {
            if (!platform.Value.DemoEnabled) return Results.NotFound();
            var user = await EnsureAsync(db, users, clock.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
            await signIn.SignInAsync(user, isPersistent: false).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        });
    }

    /// <summary>Returns the demo owner, creating or rebuilding the sample practice when needed.</summary>
    public static async Task<ApplicationUser> EnsureAsync(AppDbContext db, UserManager<ApplicationUser> users, DateTime now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(users);
        var org = await db.Organisations.FirstOrDefaultAsync(o => o.IsDemo, ct).ConfigureAwait(false);
        if (org is not null && now - org.CreatedAt > RebuildAfter)
        {
            await DeleteAsync(db, org.Id, ct).ConfigureAwait(false);
            org = null;
        }

        var user = await users.FindByEmailAsync(Email).ConfigureAwait(false);
        if (org is null)
        {
            if (user is not null) await users.DeleteAsync(user).ConfigureAwait(false);
            org = Seed(db, now);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            user = new ApplicationUser { UserName = Email, Email = Email, EmailConfirmed = true, FullName = "Tendai Moyo", Role = OrgRole.Owner, OrganisationId = org.Id, CreatedAt = now };
            // No password: the account can only be entered through the demo button.
            var created = await users.CreateAsync(user).ConfigureAwait(false);
            if (!created.Succeeded) throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
            SeedPeopleActivity(db, org.Id, user, now);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        else
        {
            // Keep the sample office agents looking alive.
            await db.Offices.Where(o => o.OrganisationId == org.Id && o.LastVerdict != "Unreachable")
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.LastSeenAt, now.AddMinutes(-4)), ct).ConfigureAwait(false);
        }

        return user!;
    }

    private static async Task DeleteAsync(AppDbContext db, Guid orgId, CancellationToken ct)
    {
        await db.HelpRequests.Where(x => x.OrganisationId == orgId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.FixJobs.Where(x => x.OrganisationId == orgId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Alerts.Where(x => x.OrganisationId == orgId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.CheckRuns.Where(x => x.OrganisationId == orgId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Compliance.Where(x => x.OrganisationId == orgId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Audit.Where(x => x.OrganisationId == orgId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Sites.Where(x => x.OrganisationId == orgId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Offices.Where(x => x.OrganisationId == orgId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Organisations.Where(x => x.Id == orgId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    private static Organisation Seed(AppDbContext db, DateTime now)
    {
        var org = new Organisation
        {
            Name = OrgName,
            Sector = "Clinic",
            StaffCount = 14,
            Plan = PlanTier.Practice,
            Status = SubscriptionStatus.Active,
            TrialEndsAt = now.AddDays(30),
            CreatedAt = now,
            IsDemo = true,
            RestrictStaffToPremises = true,
            AllowedNetworks = "203.0.113.0/28",
        };
        db.Organisations.Add(org);

        // Sample sites are never scanned: they belong to the reserved example domains.
        var sites = new[]
        {
            new MonitoredSite { OrganisationId = org.Id, Domain = "example.com", LastGrade = "B", LastScore = 81, LastScanAt = now.AddHours(-3), NextScanAt = DateTime.MaxValue, CreatedAt = now.AddDays(-40) },
            new MonitoredSite { OrganisationId = org.Id, Domain = "bookings.example.org", LastGrade = "C", LastScore = 64, LastScanAt = now.AddHours(-3), NextScanAt = DateTime.MaxValue, CreatedAt = now.AddDays(-40) },
        };
        db.Sites.AddRange(sites);
        for (var d = 29; d >= 0; d--)
        {
            var wobble = Math.Sin(d / 3.0) * 4;
            db.CheckRuns.Add(new CheckRun { OrganisationId = org.Id, Kind = CheckKind.WebsiteSecurity, Subject = "example.com", SiteId = sites[0].Id, Score = Math.Round(68 + (29 - d) * 0.45 + wobble, 1), Grade = "B", Summary = "Daily website check", Source = "scheduled", CreatedAt = now.AddDays(-d).AddHours(-3) });
        }

        db.Offices.AddRange(
            new Office { OrganisationId = org.Id, Name = "Main clinic, Avondale", TokenHash = "demo-" + Guid.NewGuid().ToString("N"), TokenHint = "demo", ExpectedDownMbps = 20, LastSeenAt = now.AddMinutes(-4), LastVerdict = "Healthy", Hostname = "RECEPTION-PC", Os = "Microsoft Windows 11 Pro", AgentVersion = "1.0.0", SupportedFixes = string.Join(',', FixCatalogue.All.Select(f => f.Id)), CreatedAt = now.AddDays(-60) },
            new Office { OrganisationId = org.Id, Name = "Borrowdale branch", TokenHash = "demo-" + Guid.NewGuid().ToString("N"), TokenHint = "demo", ExpectedDownMbps = 10, LastSeenAt = now.AddMinutes(-6), LastVerdict = "Degraded", Hostname = "NURSE-STATION", Os = "Microsoft Windows 10 Pro", AgentVersion = "1.0.0", SupportedFixes = string.Join(',', FixCatalogue.All.Select(f => f.Id)), CreatedAt = now.AddDays(-30) });

        db.Alerts.AddRange(
            new Alert { OrganisationId = org.Id, Severity = AlertSeverity.Warning, Key = "demo:ssl", Title = "Website certificate expires in 12 days", Detail = "bookings.example.org: renew the HTTPS certificate before it expires.", CreatedAt = now.AddHours(-5) },
            new Alert { OrganisationId = org.Id, Severity = AlertSeverity.Warning, Key = "demo:speed", Title = "Borrowdale branch internet is slow", Detail = "Download measured 3.1 Mbps against the expected 10 Mbps.", CreatedAt = now.AddHours(-2) },
            new Alert { OrganisationId = org.Id, Severity = AlertSeverity.Info, Key = "demo:dmarc", Title = "Email spoofing protection is not enforced", Detail = "example.com has a DMARC record set to monitor only.", CreatedAt = now.AddDays(-1) });

        db.Compliance.AddRange(
            new ComplianceState { OrganisationId = org.Id, Framework = ComplianceFrameworks.Security, AnswersJson = Answers(ComplianceFrameworks.Security, 0.7), UpdatedAt = now.AddDays(-3), UpdatedBy = "Tendai Moyo" },
            new ComplianceState { OrganisationId = org.Id, Framework = ComplianceFrameworks.DataProtection, AnswersJson = Answers(ComplianceFrameworks.DataProtection, 0.55), UpdatedAt = now.AddDays(-3), UpdatedBy = "Tendai Moyo" });
        return org;
    }

    private static void SeedPeopleActivity(AppDbContext db, Guid orgId, ApplicationUser owner, DateTime now)
    {
        var main = db.Offices.Local.First(o => o.OrganisationId == orgId);
        db.HelpRequests.AddRange(
            new HelpRequest { OrganisationId = orgId, UserId = "demo-staff-1", UserName = "Rudo Chikwanha", OfficeId = main.Id, Topic = "printer", Message = "The reception printer says offline and patients are waiting for their receipts.", AutoReply = HelpTopics.All.First(t => t.Id == "printer").Reply, SuggestedFixes = FixCatalogue.RestartPrintSpooler, Status = HelpStatus.Answered, CreatedAt = now.AddMinutes(-50) },
            new HelpRequest { OrganisationId = orgId, UserId = "demo-staff-2", UserName = "Farai Ncube", Topic = "password", Message = "I'm locked out of my email after my holiday.", AutoReply = HelpTopics.All.First(t => t.Id == "password").Reply, Status = HelpStatus.Open, Suspicious = true, CreatedAt = now.AddMinutes(-20) },
            new HelpRequest { OrganisationId = orgId, UserId = "demo-staff-3", UserName = "Nyasha Dube", Topic = "virus", Message = "A pop-up says my computer is infected and to call a number.", AutoReply = HelpTopics.All.First(t => t.Id == "virus").Reply, Status = HelpStatus.Closed, Response = "Thanks for not calling. I've checked the PC and it's clean.", RespondedByName = owner.FullName, CreatedAt = now.AddDays(-2), ClosedAt = now.AddDays(-2).AddHours(1) });

        db.FixJobs.AddRange(
            new FixJob { OrganisationId = orgId, OfficeId = main.Id, FixId = FixCatalogue.RestartPrintSpooler, Status = FixJobStatus.AwaitingApproval, RequestedById = "demo-staff-1", RequestedByName = "Rudo Chikwanha", Reason = "Reception printer offline", CreatedAt = now.AddMinutes(-45), ExpiresAt = now.AddHours(23) },
            new FixJob { OrganisationId = orgId, OfficeId = main.Id, FixId = FixCatalogue.FlushDns, Status = FixJobStatus.Succeeded, RequestedById = owner.Id, RequestedByName = owner.FullName, CreatedAt = now.AddDays(-1), ExpiresAt = now, DispatchedAt = now.AddDays(-1).AddMinutes(1), CompletedAt = now.AddDays(-1).AddMinutes(2), ResultMessage = "DNS cache cleared." });

        string[][] audit =
        [
            ["auth.signed-in", "Signed in", "Tendai Moyo", "-180"],
            ["site.added", "bookings.example.org", "Tendai Moyo", "-170"],
            ["help.asked", "Printer not printing", "Rudo Chikwanha", "-50"],
            ["fix.requested", "Restart print queue at Main clinic, Avondale", "Rudo Chikwanha", "-45"],
            ["auth.blocked-offsite", "Sign-in from outside the practice network", "Farai Ncube", "-30"],
            ["help.asked", "Password or account locked (flagged as repeated)", "Farai Ncube", "-20"],
            ["help.suspicious", "Farai Ncube: Password or account locked x3", "system", "-20"],
        ];
        foreach (var a in audit)
        {
            db.Audit.Add(new AuditEntry { OrganisationId = orgId, Action = a[0], Detail = a[1], Actor = a[2], Ip = "203.0.113.7", CreatedAt = now.AddMinutes(int.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture)) });
        }
    }

    private static string Answers(string framework, double share)
    {
        var items = ComplianceFrameworks.Items(framework) ?? [];
        var yes = (int)Math.Round(items.Count * share);
        return JsonSerializer.Serialize(items.Select((item, i) => (item.Id, i < yes)).ToDictionary(x => x.Id, x => x.Item2));
    }
}
