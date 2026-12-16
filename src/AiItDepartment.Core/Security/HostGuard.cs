using System.Net;
using System.Net.Sockets;

namespace AiItDepartment.Core.Security;

/// <summary>Decides whether the platform may probe a host on a customer's behalf.</summary>
public interface IHostGuard
{
    Task<bool> IsAllowedAsync(string host, CancellationToken ct = default);

    /// <summary>Like <see cref="IsAllowedAsync"/>, but says whether a refused host is private or simply not found.</summary>
    async Task<HostCheck> CheckAsync(string host, CancellationToken ct = default) =>
        await IsAllowedAsync(host, ct).ConfigureAwait(false) ? HostCheck.Allowed : HostCheck.NotPublic;
}

/// <summary>The result of checking a host before probing it.</summary>
public enum HostCheck
{
    Allowed,
    NotPublic,
    NotFound,
}

/// <summary>
/// Stops the hosted service being used to probe private networks (SSRF): a host is only checked when every
/// address it resolves to is a public internet address.
/// </summary>
public sealed class PublicHostGuard : IHostGuard
{
    public async Task<bool> IsAllowedAsync(string host, CancellationToken ct = default) =>
        await CheckAsync(host, ct).ConfigureAwait(false) == HostCheck.Allowed;

    public async Task<HostCheck> CheckAsync(string host, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host)) return HostCheck.NotFound;
        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return HostCheck.NotFound;
        }

        if (addresses.Length == 0) return HostCheck.NotFound;
        return addresses.All(IsPublic) ? HostCheck.Allowed : HostCheck.NotPublic;
    }

    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 0
                || b[0] == 10
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) // carrier-grade NAT
                || b[0] == 127
                || (b[0] == 169 && b[1] == 254) // link-local, cloud metadata
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 0 && b[2] == 0)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19)) // benchmarking
                || b[0] >= 224); // multicast and reserved
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            return !(address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast
                || (b[0] & 0xFE) == 0xFC // unique local fc00::/7
                || address.Equals(IPAddress.IPv6None)
                || address.Equals(IPAddress.IPv6Any));
        }

        return false;
    }
}

/// <summary>Allows everything. Used by the local CLI, where the user checks hosts from their own computer.</summary>
public sealed class AllowAllHostGuard : IHostGuard
{
    public Task<bool> IsAllowedAsync(string host, CancellationToken ct = default) => Task.FromResult(true);
}
