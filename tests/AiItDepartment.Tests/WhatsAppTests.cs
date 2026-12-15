using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AiItDepartment.Api.Platform;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AiItDepartment.Tests;

/// <summary>Stands in for Meta's Graph API and records what we sent.</summary>
internal sealed class FakeGraphHandler : HttpMessageHandler
{
    public List<(Uri Uri, string? Auth, JsonElement Body)> Requests { get; } = [];

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public string Reply { get; set; } = """{"messages":[{"id":"wamid.test"}]}""";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
        lock (Requests) Requests.Add((request.RequestUri!, request.Headers.Authorization?.ToString(), body));
        return new HttpResponseMessage(Status) { Content = new StringContent(Reply, Encoding.UTF8, "application/json") };
    }
}

public sealed class WhatsAppTests : IClassFixture<TestApiFactory>, IDisposable
{
    private const string Password = "Correct-horse-42";
    private const string Secret = "test-app-secret";
    private const string Verify = "my-verify-phrase";
    private const string NumberId = "123456789";
    private const string MyNumber = "263771234567";

    private readonly FakeGraphHandler _graph = new();
    private readonly WebApplicationFactory<Program> _app;

    public WhatsAppTests(TestApiFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("WhatsApp:PhoneNumberId", NumberId);
            b.UseSetting("WhatsApp:AccessToken", "test-token");
            b.UseSetting("WhatsApp:TemplateName", "hello_world");
            b.UseSetting("WhatsApp:TemplateLanguage", "en_US");
            b.UseSetting("WhatsApp:TemplateHasBodyParameter", "false");
            b.UseSetting("WhatsApp:AppSecret", Secret);
            b.UseSetting("WhatsApp:VerifyToken", Verify);
            b.ConfigureTestServices(s => s.AddHttpClient("whatsapp").ConfigurePrimaryHttpMessageHandler(() => _graph));
        });
        _app.ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    public void Dispose()
    {
        _app.Dispose();
        _graph.Dispose();
    }

    private async Task<Portal> OwnerWithNumberAsync(string? number = MyNumber)
    {
        var p = new Portal(_app.CreateClient());
        var org = $"Clinic-{Guid.NewGuid():N}"[..20];
        await Portal.Ok(await p.PostAsync("/api/auth/register", new { organisationName = org, sector = "Clinic", staffCount = 8, fullName = "Olivia Owner", email = $"o{Guid.NewGuid():N}@example.com", password = Password }));
        await Portal.Ok(await p.PutAsync("/api/org/profile", new
        {
            name = org, sector = "Clinic", staffCount = 8, alertEmail = (string?)null, alertWhatsApp = number is null ? null : "+" + number,
            emailAlerts = false, whatsAppAlerts = true, restrictStaffToPremises = false, restrictApproversToPremises = false,
            allowedNetworks = string.Empty, repeatThreshold = 3, repeatWindowMinutes = 60,
        }));
        return p;
    }

    [Fact]
    public async Task Test_alert_goes_to_the_saved_number_from_the_test_number()
    {
        var owner = await OwnerWithNumberAsync();
        var results = await Portal.Ok(await owner.PostAsync("/api/org/alerts/test"));
        var wa = results.EnumerateArray().Single(r => r.GetProperty("channel").GetString() == "whatsapp");
        Assert.True(wa.GetProperty("sent").GetBoolean());
        Assert.DoesNotContain(MyNumber, wa.GetProperty("message").GetString(), StringComparison.Ordinal);

        var sent = Assert.Single(_graph.Requests);
        Assert.Equal($"https://graph.facebook.com/v21.0/{NumberId}/messages", sent.Uri.ToString());
        Assert.Equal("Bearer test-token", sent.Auth);
        Assert.Equal(MyNumber, sent.Body.GetProperty("to").GetString());
        Assert.Equal("hello_world", sent.Body.GetProperty("template").GetProperty("name").GetString());
        Assert.False(sent.Body.GetProperty("template").TryGetProperty("components", out _));
    }

    [Fact]
    public async Task Test_alert_explains_Metas_refusal()
    {
        var owner = await OwnerWithNumberAsync();
        _graph.Status = HttpStatusCode.BadRequest;
        _graph.Reply = """{"error":{"message":"Recipient phone number not in allowed list","code":131030}}""";
        var results = await Portal.Ok(await owner.PostAsync("/api/org/alerts/test"));
        var wa = results.EnumerateArray().Single(r => r.GetProperty("channel").GetString() == "whatsapp");
        Assert.False(wa.GetProperty("sent").GetBoolean());
        Assert.Contains("allowed list", wa.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Contains("Add this number as a recipient", wa.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Webhook_verification_needs_the_right_phrase()
    {
        var client = _app.CreateClient();
        var good = await client.GetAsync($"/api/whatsapp/webhook?hub.mode=subscribe&hub.verify_token={Verify}&hub.challenge=12345");
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
        Assert.Equal("12345", await good.Content.ReadAsStringAsync());

        var bad = await client.GetAsync("/api/whatsapp/webhook?hub.mode=subscribe&hub.verify_token=wrong&hub.challenge=12345");
        Assert.Equal(HttpStatusCode.Forbidden, bad.StatusCode);
    }

    [Fact]
    public async Task Webhook_rejects_unsigned_or_forged_calls()
    {
        var client = _app.CreateClient();
        var body = Inbound(MyNumber, "status", "wamid.forged");
        using var unsigned = new StringContent(body, Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/whatsapp/webhook", unsigned)).StatusCode);

        using var forged = new StringContent(body, Encoding.UTF8, "application/json");
        forged.Headers.Add("X-Hub-Signature-256", "sha256=" + Sign(body, "wrong-secret"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/whatsapp/webhook", forged)).StatusCode);
        Assert.Empty(_graph.Requests);
    }

    [Fact]
    public async Task Saved_number_gets_status_reply_once_and_strangers_get_nothing()
    {
        await OwnerWithNumberAsync();
        _graph.Requests.Clear();
        var client = _app.CreateClient();
        var id = "wamid." + Guid.NewGuid().ToString("N");

        Assert.Equal(HttpStatusCode.OK, (await PostSigned(client, Inbound(MyNumber, "status", id))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostSigned(client, Inbound(MyNumber, "status", id))).StatusCode); // Meta retry
        var reply = Assert.Single(_graph.Requests);
        Assert.Equal("text", reply.Body.GetProperty("type").GetString());
        Assert.Contains("no open alerts", reply.Body.GetProperty("text").GetProperty("body").GetString(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await PostSigned(client, Inbound("263779999999", "status", "wamid." + Guid.NewGuid().ToString("N")))).StatusCode);
        Assert.Single(_graph.Requests);
    }

    [Fact]
    public void Messages_for_another_business_number_are_ignored()
    {
        var parsed = WhatsAppWebhook.Parse(Encoding.UTF8.GetBytes(Inbound(MyNumber, "hi", "wamid.1", phoneNumberId: "999")), NumberId);
        Assert.Empty(parsed);
        Assert.Single(WhatsAppWebhook.Parse(Encoding.UTF8.GetBytes(Inbound(MyNumber, "hi", "wamid.1")), NumberId));
    }

    [Theory]
    [InlineData("+263 77 123 4567", "263771234567")]
    [InlineData("263-77-123-4567", "263771234567")]
    [InlineData("0771234567", null)]
    [InlineData("hello", null)]
    public void Numbers_are_normalised_to_international_format(string input, string? expected) =>
        Assert.Equal(expected, WhatsAppAlertChannel.NormaliseNumber(input));

    [Fact]
    public void Numbers_are_masked_in_logs() => Assert.Equal("********4567", WhatsAppAlertChannel.Mask(MyNumber));

    private static Task<HttpResponseMessage> PostSigned(HttpClient client, string body)
    {
        var content = new StringContent(body, Encoding.UTF8, "application/json");
        content.Headers.Add("X-Hub-Signature-256", "sha256=" + Sign(body, Secret));
        return client.PostAsync("/api/whatsapp/webhook", content);
    }

    private static string Sign(string body, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body)));

    private static string Inbound(string from, string text, string id, string phoneNumberId = NumberId) => JsonSerializer.Serialize(new
    {
        @object = "whatsapp_business_account",
        entry = new[]
        {
            new
            {
                id = "WABA",
                changes = new[]
                {
                    new
                    {
                        field = "messages",
                        value = new
                        {
                            messaging_product = "whatsapp",
                            metadata = new { display_phone_number = "15550000000", phone_number_id = phoneNumberId },
                            messages = new[] { new { from, id, timestamp = "1700000000", type = "text", text = new { body = text } } },
                        },
                    },
                },
            },
        },
    });
}
