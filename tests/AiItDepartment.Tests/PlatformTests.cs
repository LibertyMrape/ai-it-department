using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AiItDepartment.Api.Platform;
using AiItDepartment.Core.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AiItDepartment.Tests;

/// <summary>A signed-in browser: keeps its own cookies and sends the anti-forgery header on every change.</summary>
internal sealed class Portal(HttpClient client)
{
    public HttpClient Client { get; } = client;

    private async Task<string> CsrfAsync()
    {
        var json = await Client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        return json.GetProperty("token").GetString()!;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, bool csrf = true)
    {
        using var req = new HttpRequestMessage(method, path);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (csrf) req.Headers.Add("X-CSRF-TOKEN", await CsrfAsync());
        return await Client.SendAsync(req);
    }

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null) => SendAsync(HttpMethod.Post, path, body ?? new { });

    public Task<HttpResponseMessage> PutAsync(string path, object body) => SendAsync(HttpMethod.Put, path, body);

    public Task<HttpResponseMessage> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path);

    public async Task<JsonElement> GetJsonAsync(string path)
    {
        var r = await Client.GetAsync(path);
        Assert.True(r.IsSuccessStatusCode, $"GET {path} gave {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<JsonElement> Ok(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{r.RequestMessage?.Method} {r.RequestMessage?.RequestUri} gave {(int)r.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }
}

public class PlatformTests(TestApiFactory factory) : IClassFixture<TestApiFactory>
{
    private const string Password = "Correct-horse-42";

    private Portal NewPortal() => new(factory.CreateClient());

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private async Task<(Portal Owner, string OrgName, string Email)> RegisterAsync(string? email = null)
    {
        var p = NewPortal();
        var org = Unique("Clinic");
        email ??= $"{Unique("owner")}@example.com";
        await Portal.Ok(await p.PostAsync("/api/auth/register", new { organisationName = org, sector = "Clinic", staffCount = 8, fullName = "Olivia Owner", email, password = Password }));
        return (p, org, email);
    }

    private async Task<Portal> LoginAsync(string email, string password)
    {
        var p = NewPortal();
        await Portal.Ok(await p.PostAsync("/api/auth/login", new { email, password }));
        return p;
    }

    private async Task<(Portal Member, string Id, string Email)> AddPersonAsync(Portal owner, string role = "Member")
    {
        var email = $"{Unique(role.ToLowerInvariant())}@example.com";
        var added = await Portal.Ok(await owner.PostAsync("/api/org/team", new { fullName = $"Sam {role}", email, role }));
        var member = await LoginAsync(email, added.GetProperty("temporaryPassword").GetString()!);
        return (member, added.GetProperty("id").GetString()!, email);
    }

    private async Task<(string OfficeId, HttpClient Agent)> AddOfficeAsync(Portal approver, string os = "Microsoft Windows 11 Pro")
    {
        var office = await Portal.Ok(await approver.PostAsync("/api/org/offices", new { name = "Main office", expectedDownMbps = 20.0 }));
        var token = office.GetProperty("token").GetString()!;
        Assert.StartsWith("aiit_", token, StringComparison.Ordinal);
        var agent = factory.CreateClient();
        agent.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var hb = new AgentHeartbeat("1.0.0", "RECEPTION-PC", os, "Healthy", "All good", 20, 0, 50, 0,
            ["flush-dns", "renew-ip", "set-public-dns", "restore-dns", "restart-print-spooler"], null);
        await Portal.Ok(await agent.PostAsJsonAsync("/api/agent/heartbeat", hb));
        return (office.GetProperty("id").GetString()!, agent);
    }

    [Fact]
    public async Task Register_SignsInOwner_AndMeShowsOrganisation()
    {
        var (owner, org, email) = await RegisterAsync();

        var me = await owner.GetJsonAsync("/api/org/me");

        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal("Owner", me.GetProperty("role").GetString());
        Assert.Equal(org, me.GetProperty("organisation").GetProperty("name").GetString());
        Assert.Equal("Trial", me.GetProperty("organisation").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Portal_RequiresSignIn()
    {
        var r = await NewPortal().Client.GetAsync("/api/org/me");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Changes_WithoutCsrfHeader_AreRefused()
    {
        var (owner, _, _) = await RegisterAsync();

        var r = await owner.SendAsync(HttpMethod.Post, "/api/org/sites", new { domain = "example.com" }, csrf: false);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Empty((await owner.GetJsonAsync("/api/org/sites")).EnumerateArray());
    }

    [Fact]
    public async Task Logout_EndsTheSession()
    {
        var (owner, _, _) = await RegisterAsync();
        await Portal.Ok(await owner.PostAsync("/api/auth/logout"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.Client.GetAsync("/api/org/me")).StatusCode);
    }

    [Fact]
    public async Task Login_WrongPassword_IsGeneric_AndThreeFailuresRaiseAnAlert()
    {
        var (owner, _, email) = await RegisterAsync();
        var stranger = NewPortal();

        HttpResponseMessage? last = null;
        for (var i = 0; i < 3; i++) last = await stranger.PostAsync("/api/auth/login", new { email, password = "wrong-password-1" });
        var unknown = await stranger.PostAsync("/api/auth/login", new { email = "nobody@example.com", password = "wrong-password-1" });

        Assert.Equal(HttpStatusCode.BadRequest, last!.StatusCode);
        Assert.Contains("incorrect", await last.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("incorrect", await unknown.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        var alerts = await owner.GetJsonAsync("/api/org/alerts");
        Assert.Contains(alerts.EnumerateArray(), a => a.GetProperty("title").GetString() == "Repeated failed sign-ins");
        var audit = await owner.GetJsonAsync("/api/org/audit");
        Assert.Contains(audit.EnumerateArray(), a => a.GetProperty("action").GetString() == "auth.failed");
    }

    [Fact]
    public async Task Login_LocksOutAfterFiveFailures()
    {
        var (_, _, email) = await RegisterAsync();
        var stranger = NewPortal();
        for (var i = 0; i < 5; i++) await stranger.PostAsync("/api/auth/login", new { email, password = "wrong-password-1" });

        var r = await stranger.PostAsync("/api/auth/login", new { email, password = Password });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("locked", await r.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Organisations_CannotSeeEachOthersData()
    {
        var (a, _, _) = await RegisterAsync();
        var (b, _, _) = await RegisterAsync();
        var site = await Portal.Ok(await a.PostAsync("/api/org/sites", new { domain = "clinic-a.example.com" }));
        var siteId = site.GetProperty("id").GetString();

        Assert.Empty((await b.GetJsonAsync("/api/org/sites")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/api/org/sites/{siteId}")).StatusCode);
        Assert.Single((await a.GetJsonAsync("/api/org/sites")).EnumerateArray());
    }

    [Fact]
    public async Task Staff_CannotDoAdminWork()
    {
        var (owner, _, _) = await RegisterAsync();
        var (member, _, _) = await AddPersonAsync(owner);

        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.GetAsync("/api/org/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.GetAsync("/api/org/alerts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync("/api/org/sites", new { domain = "x.example.com" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync("/api/org/team", new { fullName = "X", email = "x@example.com", role = "Owner" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.GetAsync("/api/admin/clients")).StatusCode);
    }

    [Fact]
    public async Task PremisesRule_BlocksStaffOffsite_ButNotTheOwner()
    {
        var (owner, org, _) = await RegisterAsync();
        var (member, _, memberEmail) = await AddPersonAsync(owner);
        var profile = await owner.GetJsonAsync("/api/org/profile");
        Assert.Equal(org, profile.GetProperty("name").GetString());

        // Refused without an office network.
        var bad = await owner.PutAsync("/api/org/profile", ProfileBody(org, restrictStaff: true, networks: ""));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        await Portal.Ok(await owner.PutAsync("/api/org/profile", ProfileBody(org, restrictStaff: true, networks: "203.0.113.0/24")));

        // The test server has no client address, so every request counts as off-site.
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.GetAsync("/api/org/me")).StatusCode);
        var relogin = await NewPortal().PostAsync("/api/auth/login", new { email = memberEmail, password = "irrelevant-123" });
        Assert.NotEqual(HttpStatusCode.OK, relogin.StatusCode);
        await Portal.Ok(await owner.Client.GetAsync("/api/org/me"));
        var audit = await owner.GetJsonAsync("/api/org/audit");
        Assert.Contains(audit.EnumerateArray(), a => a.GetProperty("action").GetString() == "org.settings-changed");
    }

    [Fact]
    public void PremisesNetwork_MatchesAddressesAndRanges()
    {
        var org = new Organisation { RestrictStaffToPremises = true, AllowedNetworks = "197.221.10.0/24, 41.57.64.9" };

        Assert.True(PremisesNetwork.IsAllowed(org, OrgRole.Member, IPAddress.Parse("197.221.10.77")));
        Assert.True(PremisesNetwork.IsAllowed(org, OrgRole.Member, IPAddress.Parse("::ffff:41.57.64.9")));
        Assert.False(PremisesNetwork.IsAllowed(org, OrgRole.Member, IPAddress.Parse("8.8.8.8")));
        Assert.False(PremisesNetwork.IsAllowed(org, OrgRole.Member, null));
        Assert.True(PremisesNetwork.IsAllowed(org, OrgRole.ItApprover, IPAddress.Parse("8.8.8.8")));
        Assert.True(PremisesNetwork.IsAllowed(org, OrgRole.Owner, IPAddress.Parse("8.8.8.8")));
        org.RestrictApproversToPremises = true;
        Assert.False(PremisesNetwork.IsAllowed(org, OrgRole.ItApprover, IPAddress.Parse("8.8.8.8")));
        PremisesNetwork.Parse("10.0.0.0/8, not-an-ip", out var invalid);
        Assert.Equal(["not-an-ip"], invalid);
    }

    private static object ProfileBody(string name, bool restrictStaff, string networks, string? email = null) => new
    {
        name,
        sector = "Clinic",
        staffCount = 8,
        alertEmail = email,
        alertWhatsApp = (string?)null,
        emailAlerts = email is not null,
        whatsAppAlerts = false,
        restrictStaffToPremises = restrictStaff,
        restrictApproversToPremises = false,
        allowedNetworks = networks,
        repeatThreshold = 3,
        repeatWindowMinutes = 60,
    };

    [Fact]
    public async Task AlertContacts_AreEncryptedAtRest()
    {
        var (owner, org, _) = await RegisterAsync();
        await Portal.Ok(await owner.PutAsync("/api/org/profile", ProfileBody(org, false, "", email: "alerts@clinic.example.com")));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Organisations.AsNoTracking().SingleAsync(o => o.Name == org);

        Assert.NotNull(stored.AlertEmailProtected);
        Assert.DoesNotContain("alerts@clinic", stored.AlertEmailProtected, StringComparison.Ordinal);
        Assert.Equal("alerts@clinic.example.com", (await owner.GetJsonAsync("/api/org/profile")).GetProperty("alertEmail").GetString());
    }

    [Fact]
    public async Task Agent_NeedsAValidToken_AndHeartbeatIsRecorded()
    {
        var (owner, _, _) = await RegisterAsync();
        var (officeId, agent) = await AddOfficeAsync(owner);

        var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/agent/jobs")).StatusCode);
        anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "aiit_not-a-real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/agent/jobs")).StatusCode);

        var offices = await owner.GetJsonAsync("/api/org/offices");
        var office = Assert.Single(offices.EnumerateArray());
        Assert.True(office.GetProperty("online").GetBoolean());
        Assert.Equal("RECEPTION-PC", office.GetProperty("hostname").GetString());
        var checks = await owner.GetJsonAsync("/api/org/checks");
        Assert.Contains(checks.EnumerateArray(), c => c.GetProperty("kind").GetString() == "OfficeNetwork");

        // Removing the office revokes the key at once.
        await Portal.Ok(await owner.DeleteAsync($"/api/org/offices/{officeId}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/agent/jobs")).StatusCode);
    }

    [Fact]
    public async Task RotatingTheKey_StopsTheOldOne()
    {
        var (owner, _, _) = await RegisterAsync();
        var (officeId, agent) = await AddOfficeAsync(owner);

        await Portal.Ok(await owner.PostAsync($"/api/org/offices/{officeId}/rotate-token"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/agent/jobs")).StatusCode);
    }

    [Fact]
    public async Task AdminFix_FromStaff_WaitsForApproval_ThenRunsAndCanBeUndone()
    {
        var (owner, _, _) = await RegisterAsync();
        var (officeId, agent) = await AddOfficeAsync(owner);
        var (member, _, _) = await AddPersonAsync(owner);

        var job = await Portal.Ok(await member.PostAsync("/api/org/fixes", new { officeId, fixId = "set-public-dns", reason = "Websites slow" }));
        Assert.Equal("AwaitingApproval", job.GetProperty("status").GetString());
        var jobId = job.GetProperty("id").GetString();

        // Nothing reaches the agent before approval, and staff cannot approve.
        Assert.Empty((await agent.GetFromJsonAsync<JsonElement>("/api/agent/jobs")).EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"/api/org/fixes/{jobId}/approve")).StatusCode);
        Assert.Contains((await owner.GetJsonAsync("/api/org/alerts")).EnumerateArray(), a => a.GetProperty("title").GetString() == "A fix is waiting for your approval");

        await Portal.Ok(await owner.PostAsync($"/api/org/fixes/{jobId}/approve"));
        var jobs = await agent.GetFromJsonAsync<JsonElement>("/api/agent/jobs");
        var dispatched = Assert.Single(jobs.EnumerateArray());
        Assert.Equal("set-public-dns", dispatched.GetProperty("fixId").GetString());

        var result = new AgentJobResult("Succeeded", "DNS set to 1.1.1.1", new Dictionary<string, string> { ["interface"] = "Ethernet", ["previous"] = "dhcp" });
        await Portal.Ok(await agent.PostAsJsonAsync($"/api/agent/jobs/{jobId}/result", result));

        var history = await owner.GetJsonAsync("/api/org/fixes");
        var done = history.EnumerateArray().Single(j => j.GetProperty("id").GetString() == jobId);
        Assert.Equal("Succeeded", done.GetProperty("status").GetString());
        Assert.True(done.GetProperty("canUndo").GetBoolean());

        // Staff cannot undo; the approver can, and the agent gets the saved settings back.
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"/api/org/fixes/{jobId}/undo")).StatusCode);
        await Portal.Ok(await owner.PostAsync($"/api/org/fixes/{jobId}/undo"));
        var undo = Assert.Single((await agent.GetFromJsonAsync<JsonElement>("/api/agent/jobs")).EnumerateArray());
        Assert.Equal("restore-dns", undo.GetProperty("fixId").GetString());
        Assert.Equal("Ethernet", undo.GetProperty("parameters").GetProperty("interface").GetString());

        var audit = await owner.GetJsonAsync("/api/org/audit");
        foreach (var action in new[] { "fix.requested", "fix.approved", "fix.completed", "fix.undo-requested" })
        {
            Assert.Contains(audit.EnumerateArray(), a => a.GetProperty("action").GetString() == action);
        }
    }

    [Fact]
    public async Task SafeFix_FromStaff_IsQueuedStraightAway_AndUnknownFixesAreRefused()
    {
        var (owner, _, _) = await RegisterAsync();
        var (officeId, agent) = await AddOfficeAsync(owner);
        var (member, _, _) = await AddPersonAsync(owner);

        var job = await Portal.Ok(await member.PostAsync("/api/org/fixes", new { officeId, fixId = "flush-dns" }));
        Assert.Equal("Queued", job.GetProperty("status").GetString());
        Assert.Single((await agent.GetFromJsonAsync<JsonElement>("/api/agent/jobs")).EnumerateArray());

        var bad = await member.PostAsync("/api/org/fixes", new { officeId, fixId = "format-c-drive" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var restore = await member.PostAsync("/api/org/fixes", new { officeId, fixId = "restore-dns" });
        Assert.Equal(HttpStatusCode.BadRequest, restore.StatusCode);
    }

    [Fact]
    public async Task Helpdesk_RepeatedRequests_AreFlaggedAndAlerted_AndHiddenFromStaff()
    {
        var (owner, _, _) = await RegisterAsync();
        var (member, _, _) = await AddPersonAsync(owner);

        JsonElement last = default;
        for (var i = 0; i < 3; i++) last = await Portal.Ok(await member.PostAsync("/api/org/help", new { message = $"The printer is offline again ({i})" }));

        Assert.Equal("printer", last.GetProperty("topic").GetString());
        Assert.False(last.GetProperty("suspicious").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(last.GetProperty("autoReply").GetString()));

        var flagged = await owner.GetJsonAsync("/api/org/help?suspicious=true");
        Assert.NotEmpty(flagged.EnumerateArray());
        Assert.Contains((await owner.GetJsonAsync("/api/org/alerts")).EnumerateArray(), a => a.GetProperty("title").GetString() == "Suspicious repeated requests");
        Assert.Contains((await owner.GetJsonAsync("/api/org/audit")).EnumerateArray(), a => a.GetProperty("action").GetString() == "help.suspicious");
        Assert.All((await member.GetJsonAsync("/api/org/help")).EnumerateArray(), h => Assert.False(h.GetProperty("suspicious").GetBoolean()));

        var id = last.GetProperty("id").GetString();
        await Portal.Ok(await owner.PostAsync($"/api/org/help/{id}/respond", new { response = "On my way.", close = true }));
        var mine = await member.GetJsonAsync("/api/org/help");
        Assert.Contains(mine.EnumerateArray(), h => h.GetProperty("response").GetString() == "On my way.");
    }

    [Fact]
    public async Task Helpdesk_PasswordQuestions_NeverAskForThePassword()
    {
        var (owner, _, _) = await RegisterAsync();
        var (member, _, _) = await AddPersonAsync(owner);

        var r = await Portal.Ok(await member.PostAsync("/api/org/help", new { message = "I forgot my password and can't log in" }));

        Assert.Equal("password", r.GetProperty("topic").GetString());
        Assert.Contains("do not send your password", r.GetProperty("autoReply").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PlanLimits_AreEnforced()
    {
        var (owner, _, _) = await RegisterAsync();
        for (var i = 0; i < 3; i++) await Portal.Ok(await owner.PostAsync("/api/org/sites", new { domain = $"site{i}.example.com" }));

        var fourth = await owner.PostAsync("/api/org/sites", new { domain = "site4.example.com" });

        Assert.Equal(HttpStatusCode.BadRequest, fourth.StatusCode);
        Assert.Contains("plan", await fourth.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Team_ResetPassword_UnlocksAndIssuesNewTemporaryPassword()
    {
        var (owner, _, _) = await RegisterAsync();
        var (_, memberId, memberEmail) = await AddPersonAsync(owner);
        for (var i = 0; i < 5; i++) await NewPortal().PostAsync("/api/auth/login", new { email = memberEmail, password = "wrong-password-1" });
        var team = await owner.GetJsonAsync("/api/org/team");
        Assert.True(team.EnumerateArray().Single(t => t.GetProperty("id").GetString() == memberId).GetProperty("lockedOut").GetBoolean());

        var reset = await Portal.Ok(await owner.PostAsync($"/api/org/team/{memberId}/reset-password"));

        await LoginAsync(memberEmail, reset.GetProperty("temporaryPassword").GetString()!);
    }

    [Fact]
    public async Task Compliance_Saves_AndQuarterlyReportIncludesIt()
    {
        var (owner, org, _) = await RegisterAsync();
        var checklist = await owner.GetJsonAsync("/api/org/compliance/data-protection");
        var first = checklist.GetProperty("items")[0].GetProperty("id").GetString()!;

        var saved = await Portal.Ok(await owner.PutAsync("/api/org/compliance/data-protection", new { answers = new Dictionary<string, bool> { [first] = true, ["made-up"] = true } }));
        Assert.True(saved.GetProperty("percent").GetDouble() > 0);

        var html = await owner.Client.GetStringAsync("/api/org/reports/quarterly?format=html");
        Assert.Contains(org, html, StringComparison.Ordinal);
        Assert.Contains("Data protection", html, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Client.GetAsync("/api/org/compliance/unknown")).StatusCode);
    }

    [Fact]
    public async Task Export_AndDelete_RemoveEverything()
    {
        var (owner, org, email) = await RegisterAsync();
        await Portal.Ok(await owner.PostAsync("/api/org/sites", new { domain = "export.example.com" }));

        var export = await owner.Client.GetStringAsync("/api/org/export");
        Assert.Contains("export.example.com", export, StringComparison.Ordinal);
        Assert.DoesNotContain("PasswordHash", export, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync("/api/org/delete", new { confirmName = "wrong" })).StatusCode);
        await Portal.Ok(await owner.PostAsync("/api/org/delete", new { confirmName = org }));

        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.Client.GetAsync("/api/org/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await NewPortal().PostAsync("/api/auth/login", new { email, password = Password })).StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Organisations.AnyAsync(o => o.Name == org));
    }

    [Fact]
    public async Task ProviderConsole_IsOnlyForProviderStaff()
    {
        var (provider, _, _) = await RegisterAsync("provider@example.com");
        var (clinic, clinicName, _) = await RegisterAsync();

        var clients = await provider.GetJsonAsync("/api/admin/clients");
        var row = clients.EnumerateArray().Single(c => c.GetProperty("name").GetString() == clinicName);
        await Portal.Ok(await provider.PutAsync($"/api/admin/clients/{row.GetProperty("id").GetString()}/subscription", new { status = "Active", plan = "Group" }));

        Assert.Equal("Group", (await clinic.GetJsonAsync("/api/org/me")).GetProperty("organisation").GetProperty("plan").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await clinic.Client.GetAsync("/api/admin/clients")).StatusCode);
    }

    [Fact]
    public async Task PortalPage_IsServedForDeepLinks()
    {
        var r = await NewPortal().Client.GetAsync("/app/help");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("<div id=\"root\">", await r.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
