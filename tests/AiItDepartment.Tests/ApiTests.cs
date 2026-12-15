using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AiItDepartment.Core.Network;
using AiItDepartment.Core.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AiItDepartment.Tests;

public sealed class TestApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "aiit-tests-" + Guid.NewGuid().ToString("N"));

    public TestApiFactory()
    {
        // Cookies are Secure-only, so talk to the test server over https.
        ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Llm:Enabled", "false");
        builder.UseSetting("DataDirectory", _dataDir);
        builder.UseSetting("Monitoring:Enabled", "false");
        builder.UseSetting("RateLimits:AuthPerMinute", "1000");
        builder.UseSetting("Platform:AdminEmails:0", "provider@example.com");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<INetworkProbe>(new FakeNetworkProbe());
            s.AddSingleton<ISecurityProbe>(FakeSecurityProbe.WellConfigured());
            s.AddSingleton<IHostGuard>(new AllowAllHostGuard());
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(_dataDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}

public class ApiTests(TestApiFactory factory) : IClassFixture<TestApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Health_ReportsOfflineMode()
    {
        var json = await Json(await _client.GetAsync("/api/health"));

        Assert.Equal("ok", json.GetProperty("status").GetString());
        Assert.Equal("offline-rules", json.GetProperty("mode").GetString());
    }

    [Fact]
    public async Task Index_IsServedWithSecurityHeaders()
    {
        var r = await _client.GetAsync("/");
        var html = await r.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("id=\"brand\"", html, StringComparison.Ordinal);
        Assert.Equal("DENY", r.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", r.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Chat_RoutesAndReturnsDownloadableReport()
    {
        var r = await _client.PostAsJsonAsync("/api/chat", new { message = "Is example.com secure?" });
        var json = await Json(r);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("SecurityScan", json.GetProperty("intent").GetString());
        var id = json.GetProperty("reportId").GetString();

        var md = await _client.GetAsync($"/api/reports/{id}?format=md");
        Assert.Equal("text/markdown", md.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("# Security Check: example.com", await md.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains(".md", md.Content.Headers.ContentDisposition!.FileName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Chat_RejectsEmptyMessage() =>
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/api/chat", new { message = "" })).StatusCode);

    [Fact]
    public async Task Size_ReturnsRecommendationAndHtmlReport()
    {
        var r = await _client.PostAsJsonAsync("/api/size", new { staff = 12, devices = 20, videoCallsPerDay = 8, cloudApps = 4, posTerminals = 2, cctvCameras = 4, backupGbPerDay = 10 });
        var json = await Json(r);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("Recommended", json.GetProperty("reply").GetString(), StringComparison.Ordinal);
        var primary = json.GetProperty("data").GetProperty("recommendation").GetProperty("primary").GetProperty("name").GetString();
        Assert.False(string.IsNullOrEmpty(primary));

        var html = await _client.GetAsync($"/api/reports/{json.GetProperty("reportId").GetString()}?format=html");
        Assert.Equal("text/html", html.Content.Headers.ContentType!.MediaType);
        Assert.Contains("<h1>Connectivity &amp; Cloud Sizing</h1>", await html.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Size_ValidatesInput() =>
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/api/size", new { staff = 0 })).StatusCode);

    [Fact]
    public async Task Secure_PortScanWithoutOwnership_IsRejected()
    {
        var r = await _client.PostAsJsonAsync("/api/secure", new { domain = "example.com", scanPorts = true });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("own", (await Json(r)).GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Secure_InvalidDomain_IsRejected() =>
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/api/secure", new { domain = "not a domain" })).StatusCode);

    [Fact]
    public async Task Secure_ValidDomain_ReturnsGrade()
    {
        var json = await Json(await _client.PostAsJsonAsync("/api/secure", new { domain = "example.com" }));

        Assert.Equal("A", json.GetProperty("data").GetProperty("grade").GetString());
    }

    [Fact]
    public async Task Diagnose_UsesInjectedProbe()
    {
        var json = await Json(await _client.PostAsJsonAsync("/api/diagnose", new { }));

        Assert.Equal("Healthy", json.GetProperty("data").GetProperty("verdict").GetString());
    }

    [Fact]
    public async Task Checklist_ItemsAndScoring()
    {
        var items = await Json(await _client.GetAsync("/api/checklist"));
        Assert.Equal(10, items.GetArrayLength());

        var scored = await Json(await _client.PostAsJsonAsync("/api/checklist", new { answers = new Dictionary<string, bool> { ["mfa"] = true } }));
        Assert.Contains("15/100", scored.GetProperty("reply").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Route_ExplainsPlannerDecision()
    {
        var json = await Json(await _client.GetAsync("/api/route?message=why%20is%20the%20wifi%20slow"));

        Assert.Equal("NetworkDiagnosis", json.GetProperty("intent").GetString());
    }

    [Fact]
    public async Task UnknownReport_Is404() =>
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/reports/doesnotexist")).StatusCode);
}
