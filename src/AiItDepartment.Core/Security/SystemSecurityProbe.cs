using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using DnsClient;

namespace AiItDepartment.Core.Security;

/// <summary>Real probe: SslStream for TLS, HttpClient for headers, DnsClient.NET for TXT records, TCP connect for ports.</summary>
public sealed class SystemSecurityProbe : ISecurityProbe
{
    private static readonly HttpClient Http = CreateClient(followRedirects: true);
    private static readonly HttpClient NoRedirectHttp = CreateClient(followRedirects: false);
    private readonly ILookupClient _dns;

    public SystemSecurityProbe(ILookupClient? dns = null)
    {
        _dns = dns ?? new LookupClient(new LookupClientOptions { Timeout = TimeSpan.FromSeconds(5), Retries = 1, UseCache = true });
    }

    private static HttpClient CreateClient(bool followRedirects)
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = followRedirects, ConnectTimeout = TimeSpan.FromSeconds(8) };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AiItDepartment-SecurityCheck/1.0 (+https://github.com/LibertyMrape/ai-it-department)");
        return client;
    }

    public async Task<TlsInfo> GetTlsInfoAsync(string host, int port = 443, CancellationToken ct = default)
    {
        X509Certificate2? cert = null;
        var errors = SslPolicyErrors.None;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            // We deliberately accept any certificate here so we can *report* on invalid ones; no data is sent over this connection.
#pragma warning disable CA5359
            await using var ssl = new SslStream(tcp.GetStream(), false, (_, c, _, e) =>
            {
                if (c is not null)
                {
                    cert = new X509Certificate2(c);
                }

                errors = e;
                return true; // inspect, don't enforce
            });
#pragma warning restore CA5359
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token).ConfigureAwait(false);
            var protocol = ssl.SslProtocol switch
            {
                SslProtocols.Tls13 => "TLS 1.3",
                SslProtocols.Tls12 => "TLS 1.2",
#pragma warning disable SYSLIB0039, CA5397 // legacy protocols are reported, never requested
                SslProtocols.Tls11 => "TLS 1.1",
                SslProtocols.Tls => "TLS 1.0",
#pragma warning restore SYSLIB0039, CA5397
                var other => other.ToString(),
            };
            using (cert)
            {
                return new TlsInfo(host, true, protocol, cert?.Subject, cert?.Issuer,
                    cert is null ? null : new DateTimeOffset(cert.NotBefore.ToUniversalTime()),
                    cert is null ? null : new DateTimeOffset(cert.NotAfter.ToUniversalTime()),
                    (errors & SslPolicyErrors.RemoteCertificateChainErrors) == 0,
                    (errors & SslPolicyErrors.RemoteCertificateNameMismatch) == 0);
            }
        }
        catch (Exception ex) when (ex is SocketException or AuthenticationException or IOException or OperationCanceledException)
        {
            cert?.Dispose();
            return new TlsInfo(host, false, null, null, null, null, null, false, false, ex.Message);
        }
    }

    public async Task<HttpProbeResult> GetHttpAsync(string host, CancellationToken ct = default)
    {
        var url = $"https://{host}/";
        bool? redirects = null;
        try
        {
            using var plain = await NoRedirectHttp.GetAsync(new Uri($"http://{host}/"), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var location = plain.Headers.Location;
            redirects = (int)plain.StatusCode is >= 300 and < 400 && location is not null &&
                        (location.IsAbsoluteUri ? location.Scheme == Uri.UriSchemeHttps : false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            redirects = null; // port 80 closed is fine
        }

        try
        {
            using var response = await Http.GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in response.Headers.Concat(response.Content.Headers))
            {
                headers[h.Key] = string.Join(", ", h.Value);
            }

            return new HttpProbeResult(response.RequestMessage?.RequestUri?.ToString() ?? url, true, (int)response.StatusCode, headers, redirects);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new HttpProbeResult(url, false, 0, new Dictionary<string, string>(), redirects, ex.Message);
        }
    }

    public async Task<IReadOnlyList<string>> GetTxtRecordsAsync(string name, CancellationToken ct = default)
    {
        try
        {
            var result = await _dns.QueryAsync(name, QueryType.TXT, cancellationToken: ct).ConfigureAwait(false);
            return [.. result.Answers.TxtRecords().Select(r => string.Concat(r.Text))];
        }
        catch (DnsResponseException)
        {
            return [];
        }
    }

    public async Task<bool> IsPortOpenAsync(string host, int port, int timeoutMs, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return tcp.Connected;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>True when the address is private/loopback (used to warn before scanning internal hosts).</summary>
    public static bool IsPrivateAddress(IPAddress ip)
    {
        ArgumentNullException.ThrowIfNull(ip);
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        return ip.AddressFamily == AddressFamily.InterNetwork &&
               (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168));
    }
}
