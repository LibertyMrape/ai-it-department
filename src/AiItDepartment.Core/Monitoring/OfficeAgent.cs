using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AiItDepartment.Core.Fixes;
using AiItDepartment.Core.Network;

namespace AiItDepartment.Core.Monitoring;

public sealed class OfficeAgentOptions
{
    public required Uri Server { get; init; }
    public required string Token { get; init; }
    public bool AllowHttp { get; init; }

    /// <summary>How often to run the download speed test. It uses about 10 MB, so not every check.</summary>
    public TimeSpan SpeedTestEvery { get; init; } = TimeSpan.FromHours(6);

    public double? ExpectedDownMbps { get; init; }
    public string Version { get; init; } = typeof(OfficeAgent).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
}

/// <summary>
/// The office agent: checks the office network, reports to the service, and runs approved fixes from the
/// built-in allow list. It never receives commands, only fix ids, and never asks for or stores passwords.
/// </summary>
public sealed class OfficeAgent : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private readonly HttpClient _http;
    private readonly OfficeAgentOptions _options;
    private readonly INetworkProbe _probe;
    private readonly FixRunner _fixes;
    private readonly TimeProvider _clock;
    private DateTimeOffset _lastSpeedTest = DateTimeOffset.MinValue;

    public OfficeAgent(OfficeAgentOptions options, INetworkProbe probe, FixRunner fixes, HttpMessageHandler? handler = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Server.Scheme != Uri.UriSchemeHttps && !options.AllowHttp)
        {
            throw new ArgumentException("The server address must start with https:// so the office token is never sent in the clear.", nameof(options));
        }

        _options = options;
        _probe = probe;
        _fixes = fixes;
        _clock = clock ?? TimeProvider.System;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = options.Server;
        _http.Timeout = TimeSpan.FromSeconds(60);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Token);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"aiit-agent/{options.Version}");
    }

    public IEnumerable<string> SupportedFixes => _fixes.Supported.Select(f => f.Id);

    public async Task<(AgentHeartbeatResponse Response, NetworkDiagnosis Diagnosis)> HeartbeatAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var speed = _options.SpeedTestEvery > TimeSpan.Zero && now - _lastSpeedTest >= _options.SpeedTestEvery;
        var service = new NetworkDiagnosticsService(_probe, new DiagnosticsOptions { RunThroughput = speed, ExpectedDownMbps = _options.ExpectedDownMbps });
        var diagnosis = await service.RunAsync(ct).ConfigureAwait(false);
        if (speed) _lastSpeedTest = now;

        var report = NetworkDiagnosticsService.BuildReport(diagnosis);
        var m = diagnosis.Measurements;
        var external = m.Pings.Where(p => p.Reachable).ToList();
        var hb = new AgentHeartbeat(
            _options.Version,
            Environment.MachineName,
            System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            diagnosis.Verdict,
            report.Summary,
            external.Count > 0 ? external.Average(p => p.AvgMs ?? 0) : null,
            m.Pings.Count > 0 ? m.Pings.Average(p => p.LossPercent) : null,
            m.Throughput is { Success: true } t ? t.Mbps : null,
            m.Gateway?.LossPercent,
            SupportedFixes.ToList(),
            report);
        using var res = await _http.PostAsJsonAsync("api/agent/heartbeat", hb, Json, ct).ConfigureAwait(false);
        await EnsureOkAsync(res, ct).ConfigureAwait(false);
        var body = await res.Content.ReadFromJsonAsync<AgentHeartbeatResponse>(Json, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Empty reply from the server.");
        return (body, diagnosis);
    }

    /// <summary>Fetches approved fixes, runs each one, and reports the outcome. Returns what was run.</summary>
    public async Task<IReadOnlyList<(AgentJob Job, FixOutcome Outcome)>> RunJobsAsync(CancellationToken ct = default)
    {
        using var res = await _http.GetAsync(new Uri("api/agent/jobs", UriKind.Relative), ct).ConfigureAwait(false);
        await EnsureOkAsync(res, ct).ConfigureAwait(false);
        var jobs = await res.Content.ReadFromJsonAsync<List<AgentJob>>(Json, ct).ConfigureAwait(false) ?? [];
        var done = new List<(AgentJob, FixOutcome)>();
        foreach (var job in jobs)
        {
            var outcome = await _fixes.RunAsync(job.FixId, job.Parameters, ct).ConfigureAwait(false);
            var result = new AgentJobResult(outcome.Status.ToString(), outcome.Message, outcome.RollbackData);
            using var post = await _http.PostAsJsonAsync($"api/agent/jobs/{job.Id}/result", result, Json, ct).ConfigureAwait(false);
            await EnsureOkAsync(post, ct).ConfigureAwait(false);
            done.Add((job, outcome));
        }

        return done;
    }

    private static async Task EnsureOkAsync(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.IsSuccessStatusCode) return;
        if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            throw new UnauthorizedAccessException("The server did not accept this office's token. It may have been rotated or the office removed.");
        }

        var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        throw new HttpRequestException($"Server returned {(int)res.StatusCode}: {(text.Length > 200 ? text[..200] : text)}");
    }

    public void Dispose() => _http.Dispose();
}
