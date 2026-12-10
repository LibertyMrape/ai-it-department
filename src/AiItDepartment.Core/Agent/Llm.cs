using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace AiItDepartment.Core.Agent;

/// <summary>Settings for an OpenAI-compatible chat completions endpoint.</summary>
public sealed record LlmOptions(string ApiKey, string BaseUrl, string Model)
{
    public static LlmOptions? FromEnvironment()
    {
        var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) return null;
        var baseUrl = Environment.GetEnvironmentVariable("OPENAI_BASE_URL");
        var model = Environment.GetEnvironmentVariable("OPENAI_MODEL");
        return new LlmOptions(key, string.IsNullOrWhiteSpace(baseUrl) ? "https://api.openai.com/v1" : baseUrl.TrimEnd('/'),
            string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model);
    }
}

/// <summary>Minimal chat-completions client abstraction (mockable for tests).</summary>
public interface ILlmClient
{
    string Model { get; }

    /// <summary>Sends messages + tool definitions; returns the assistant message object (choices[0].message).</summary>
    Task<JsonObject> CompleteAsync(JsonArray messages, JsonArray tools, CancellationToken ct = default);
}

/// <summary>Works with OpenAI and any compatible server (Azure OpenAI proxy, Ollama, LM Studio, OpenRouter...).</summary>
public sealed class OpenAiCompatibleClient(HttpClient http, LlmOptions options) : ILlmClient
{
    public string Model => options.Model;

    public async Task<JsonObject> CompleteAsync(JsonArray messages, JsonArray tools, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["model"] = options.Model,
            ["messages"] = messages.DeepClone(),
            ["temperature"] = 0.2,
        };
        if (tools.Count > 0)
        {
            body["tools"] = tools.DeepClone();
            body["tool_choice"] = "auto";
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(options.BaseUrl + "/chat/completions"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"LLM endpoint returned {(int)response.StatusCode}: {Truncate(json, 300)}");
        }

        var root = JsonNode.Parse(json) ?? throw new InvalidOperationException("Empty LLM response.");
        return root["choices"]?[0]?["message"]?.AsObject() ?? throw new InvalidOperationException("LLM response had no message.");
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}

/// <summary>JSON-schema tool definitions exposed to the LLM (function calling).</summary>
public static class ToolDefinitions
{
    public static JsonArray All() =>
    [
        Fn(AgentToolbox.NetworkTool, "Measure this office's internet: ping latency/jitter/packet loss to public hosts and the router, DNS lookup time, download throughput, Wi-Fi vs wired. Use for slow/unstable internet complaints.",
            new JsonObject { ["expectedDownMbps"] = new JsonObject { ["type"] = "number", ["description"] = "Speed the business pays for, if mentioned." } }, []),
        Fn(AgentToolbox.SizingTool, "Estimate required bandwidth for a small business and recommend the cheapest connectivity plan and cloud bundle from the catalogue.",
            new JsonObject
            {
                ["staff"] = Int("Number of staff"),
                ["devices"] = Int("Total devices (PCs, phones, tablets, printers)"),
                ["videoCallsPerDay"] = Int("Video calls per day across the business"),
                ["cloudApps"] = Int("Cloud/SaaS apps in daily use"),
                ["posTerminals"] = Int("Card machines / POS terminals"),
                ["cctvCameras"] = Int("CCTV cameras"),
                ["cctvCloudRecording"] = new JsonObject { ["type"] = "boolean", ["description"] = "Cameras record continuously to the cloud" },
                ["backupGbPerDay"] = new JsonObject { ["type"] = "number", ["description"] = "GB of changed data to back up off-site per day" },
                ["availableTechnologies"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Fibre", "LTE", "Satellite") } },
            }, ["staff"]),
        Fn(AgentToolbox.SecurityTool, "Check a website/domain: HTTPS certificate expiry & TLS version, security headers (HSTS, CSP, X-Frame-Options...), SPF and DMARC records. Port checks ONLY if the user explicitly confirms they own the host.",
            new JsonObject
            {
                ["domain"] = new JsonObject { ["type"] = "string" },
                ["scanPorts"] = new JsonObject { ["type"] = "boolean" },
                ["ownershipConfirmed"] = new JsonObject { ["type"] = "boolean", ["description"] = "True only if the user stated they own or are authorised to test the host." },
            }, ["domain"]),
        Fn(AgentToolbox.ChecklistTool, "Score the small-business security checklist. Keys: mfa, backups, backup-test, updates, antivirus, passwords, wifi, training, admin, offboarding. Call with empty answers to get the questions.",
            new JsonObject { ["answers"] = new JsonObject { ["type"] = "object", ["additionalProperties"] = new JsonObject { ["type"] = "boolean" } } }, []),
        Fn(AgentToolbox.PlansTool, "List the connectivity plans and cloud bundles in the catalogue with prices.", new JsonObject(), []),
    ];

    private static JsonObject Int(string d) => new() { ["type"] = "integer", ["minimum"] = 0, ["description"] = d };

    private static JsonObject Fn(string name, string description, JsonObject props, string[] required) => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = props,
                ["required"] = new JsonArray([.. required.Select(r => (JsonNode?)JsonValue.Create(r))]),
            },
        },
    };
}
