using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace AiItDepartment.Api.Platform;

/// <summary>Encrypts personal and sensitive fields before they are written to the database.</summary>
public sealed class FieldProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("AiItDepartment.Fields.v1");

    public string? Protect(string? plain) => string.IsNullOrEmpty(plain) ? null : _protector.Protect(plain);

    public string? Unprotect(string? cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return null;
        try
        {
            return _protector.Unprotect(cipher);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

/// <summary>Office agent tokens: random, shown once, stored only as a SHA-256 hash.</summary>
public static class AgentTokens
{
    public const string Prefix = "aiit_";

    public static string Create() =>
        Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token ?? string.Empty)));

    public static string Hint(string token) => token.Length >= 4 ? token[^4..] : token;

    /// <summary>Generates a temporary password that satisfies the password policy.</summary>
    public static string TemporaryPassword()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
        var chars = new char[14];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return "Tmp-" + new string(chars) + "9a";
    }
}

/// <summary>Writes the audit trail: who did what, when, from where. Never stores passwords, tokens or full phone numbers.</summary>
public sealed class AuditLog(AppDbContext db, IHttpContextAccessor http)
{
    public async Task WriteAsync(Guid? orgId, string action, string detail, string? userId = null, string? actor = null, CancellationToken ct = default)
    {
        var ctx = http.HttpContext;
        db.Audit.Add(new AuditEntry
        {
            OrganisationId = orgId,
            UserId = userId ?? ctx?.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            Actor = actor ?? ctx?.User.Identity?.Name ?? "system",
            Action = action,
            Detail = detail.Length > 1000 ? detail[..1000] : detail,
            Ip = ctx?.Connection.RemoteIpAddress?.ToString(),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}

public sealed record SubscriptionPlan(
    PlanTier Tier,
    string Name,
    decimal MonthlyUsd,
    int MaxSites,
    int MaxOffices,
    int MaxUsers,
    bool WhatsAppAlerts,
    string BestFor);

/// <summary>Pilot pricing in US dollars. Billing is not switched on: plan changes are recorded and handled by the provider.</summary>
public static class SubscriptionPlans
{
    public const decimal SetupFeeUsd = 150;

    public const string BillingNote =
        "Online payment is not switched on yet. Plan changes are recorded here and confirmed by your provider, who invoices you directly.";

    public static readonly IReadOnlyList<SubscriptionPlan> All =
    [
        new(PlanTier.Starter, "Starter", 35, MaxSites: 1, MaxOffices: 1, MaxUsers: 5, WhatsAppAlerts: false, "Single-doctor rooms and small pharmacies"),
        new(PlanTier.Practice, "Practice", 75, MaxSites: 3, MaxOffices: 2, MaxUsers: 15, WhatsAppAlerts: true, "Clinics and dental practices with 5 to 30 staff"),
        new(PlanTier.Group, "Group", 140, MaxSites: 10, MaxOffices: 5, MaxUsers: 50, WhatsAppAlerts: true, "Practices with several branches"),
    ];

    public static SubscriptionPlan For(PlanTier tier) => All.First(p => p.Tier == tier);
}
