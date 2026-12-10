using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AiItDepartment.Core.Network;

/// <summary>Real implementation using System.Net.NetworkInformation.Ping, Dns and HttpClient.</summary>
public sealed class SystemNetworkProbe(HttpClient? httpClient = null) : INetworkProbe
{
    private readonly HttpClient _http = httpClient ?? new HttpClient();

    public async Task<PingStats> PingAsync(string host, int count, int timeoutMs, CancellationToken ct = default)
    {
        var times = new List<double>();
        string? error = null;
        using var ping = new Ping();
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(host, TimeSpan.FromMilliseconds(timeoutMs), cancellationToken: ct).ConfigureAwait(false);
                if (reply.Status == IPStatus.Success)
                {
                    times.Add(reply.RoundtripTime);
                }
                else
                {
                    error ??= reply.Status.ToString();
                }
            }
            catch (PingException ex)
            {
                error ??= ex.InnerException?.Message ?? ex.Message;
            }

            if (i < count - 1)
            {
                await Task.Delay(150, ct).ConfigureAwait(false);
            }
        }

        return NetworkMath.Summarise(host, count, times, times.Count == 0 ? error : null);
    }

    public async Task<DnsTiming> ResolveAsync(string host, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            sw.Stop();
            return new DnsTiming(host, true, Math.Round(sw.Elapsed.TotalMilliseconds, 1), [.. addresses.Select(a => a.ToString())]);
        }
        catch (SocketException ex)
        {
            sw.Stop();
            return new DnsTiming(host, false, Math.Round(sw.Elapsed.TotalMilliseconds, 1), [], ex.Message);
        }
    }

    public async Task<ThroughputResult> DownloadAsync(string url, TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var sw = Stopwatch.StartNew();
        long total = 0;
        try
        {
            using var response = await _http.GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
            {
                total += read;
            }

            sw.Stop();
            return new ThroughputResult(url, true, total, sw.Elapsed.TotalSeconds);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && total > 0)
        {
            // Timed out mid-download: still a valid (partial) measurement.
            sw.Stop();
            return new ThroughputResult(url, true, total, sw.Elapsed.TotalSeconds);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            sw.Stop();
            return new ThroughputResult(url, false, total, sw.Elapsed.TotalSeconds, ex.Message);
        }
    }

    public IReadOnlyList<InterfaceInfo> GetInterfaces()
    {
        var list = new List<InterfaceInfo>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            IPInterfaceProperties props;
            try
            {
                props = nic.GetIPProperties();
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            var addresses = props.UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString())
                .ToList();
            var gateways = props.GatewayAddresses
                .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))
                .Select(g => g.Address.ToString())
                .ToList();
            var dns = props.DnsAddresses
                .Where(d => d.AddressFamily == AddressFamily.InterNetwork)
                .Select(d => d.ToString())
                .ToList();
            var speed = nic.Speed > 0 ? nic.Speed / 1_000_000 : 0;
            list.Add(new InterfaceInfo(nic.Name, nic.Description, nic.NetworkInterfaceType.ToString(), nic.OperationalStatus == OperationalStatus.Up, speed, addresses, gateways, dns));
        }

        return [.. list.OrderByDescending(i => i.IsUp).ThenByDescending(i => i.Gateways.Count)];
    }
}
