using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using AiItDepartment.Core;

namespace AiItDepartment.Api.Platform;

/// <summary>
/// Receives messages people send to the business WhatsApp number (Meta's test number during development).
/// Only the WhatsApp contact saved in an organisation's Settings gets answers, so a stranger who finds the
/// number learns nothing. Every call must carry Meta's signature, checked with the app secret.
/// </summary>
public static class WhatsAppWebhook
{
    private const int MaxBodyBytes = 64 * 1024;

    public static void MapWhatsAppWebhook(this IEndpointRouteBuilder app)
    {
        var hook = app.MapGroup("/api/whatsapp/webhook").RequireRateLimiting("webhook");

        // Meta calls this once when you save the webhook address, to check you own it.
        hook.MapGet(string.Empty, (HttpContext ctx, IOptions<WhatsAppOptions> options) =>
        {
            var o = options.Value;
            var q = ctx.Request.Query;
            if (string.IsNullOrWhiteSpace(o.VerifyToken) || q["hub.mode"] != "subscribe") return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (!FixedEquals(q["hub.verify_token"].ToString(), o.VerifyToken)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var challenge = q["hub.challenge"].ToString();
            return challenge.Length is > 0 and <= 200 && challenge.All(char.IsAsciiLetterOrDigit)
                ? Results.Text(challenge, "text/plain")
                : Results.BadRequest();
        });

        hook.MapPost(string.Empty, async (HttpContext ctx, IOptions<WhatsAppOptions> options, AppDbContext db, FieldProtector fields,
            WhatsAppAlertChannel whatsapp, WhatsAppInboundLog seen, AuditLog audit, ILoggerFactory logs, CancellationToken ct) =>
        {
            var o = options.Value;
            if (string.IsNullOrWhiteSpace(o.AppSecret)) return Results.NotFound();
            if (ctx.Request.ContentLength is > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            using var buffer = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(buffer, ct).ConfigureAwait(false);
            if (buffer.Length > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var body = buffer.ToArray();
            if (!SignatureValid(body, ctx.Request.Headers["X-Hub-Signature-256"].ToString(), o.AppSecret)) return Results.Unauthorized();

            var log = logs.CreateLogger("WhatsAppWebhook");
            List<InboundMessage> messages;
            try
            {
                messages = Parse(body, o.PhoneNumberId);
            }
            catch (JsonException)
            {
                return Results.BadRequest();
            }

            foreach (var m in messages)
            {
                if (!seen.FirstTime(m.Id)) continue;
                var org = await FindOrganisationAsync(db, fields, m.From, ct).ConfigureAwait(false);
                if (org is null)
                {
                    if (log.IsEnabled(LogLevel.Information)) log.LogInformation("WhatsApp message from unknown number {Number} ignored", WhatsAppAlertChannel.Mask(m.From));
                    continue;
                }

                var command = m.Text.Trim().ToUpperInvariant();
                await audit.WriteAsync(org.Id, "whatsapp.inbound", $"{WhatsAppAlertChannel.Mask(m.From)}: {(command.Length > 40 ? command[..40] : command)}", actor: "whatsapp", ct: ct).ConfigureAwait(false);
                var reply = await ReplyForAsync(db, org, command, ct).ConfigureAwait(false);
                var (ok, error) = await whatsapp.SendTextAsync(m.From, reply, ct).ConfigureAwait(false);
                if (!ok && log.IsEnabled(LogLevel.Warning)) log.LogWarning("WhatsApp reply to {Number} failed: {Error}", WhatsAppAlertChannel.Mask(m.From), error);
            }

            // Always 200 once the signature is good, or Meta keeps retrying.
            return Results.Ok();
        });
    }

    public sealed record InboundMessage(string Id, string From, string Text);

    /// <summary>Checks Meta's "sha256=&lt;hex&gt;" signature of the raw body in constant time.</summary>
    public static bool SignatureValid(byte[] body, string? header, string secret)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (string.IsNullOrEmpty(header) || !header.StartsWith("sha256=", StringComparison.Ordinal)) return false;
        byte[] given;
        try
        {
            given = Convert.FromHexString(header["sha256=".Length..]);
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body);
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }

    /// <summary>Text messages sent to our own business number. Anything addressed to another number id is ignored.</summary>
    public static List<InboundMessage> Parse(byte[] body, string? phoneNumberId)
    {
        var result = new List<InboundMessage>();
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("entry", out var entries) || entries.ValueKind != JsonValueKind.Array) return result;
        foreach (var entry in entries.EnumerateArray())
        {
            if (!entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array) continue;
            foreach (var change in changes.EnumerateArray())
            {
                if (!change.TryGetProperty("value", out var value)) continue;
                var target = value.TryGetProperty("metadata", out var meta) && meta.TryGetProperty("phone_number_id", out var pid) ? pid.GetString() : null;
                if (string.IsNullOrEmpty(phoneNumberId) || target != phoneNumberId) continue;
                if (!value.TryGetProperty("messages", out var msgs) || msgs.ValueKind != JsonValueKind.Array) continue;
                foreach (var msg in msgs.EnumerateArray())
                {
                    var type = msg.TryGetProperty("type", out var t) ? t.GetString() : null;
                    var id = msg.TryGetProperty("id", out var i) ? i.GetString() : null;
                    var from = WhatsAppAlertChannel.NormaliseNumber(msg.TryGetProperty("from", out var f) ? f.GetString() : null);
                    var text = type == "text" && msg.TryGetProperty("text", out var tx) && tx.TryGetProperty("body", out var b) ? b.GetString() : null;
                    if (id is null || from is null || text is null) continue;
                    result.Add(new InboundMessage(id, from, text.Length > 500 ? text[..500] : text));
                }
            }
        }

        return result;
    }

    private static async Task<Organisation?> FindOrganisationAsync(AppDbContext db, FieldProtector fields, string from, CancellationToken ct)
    {
        // Numbers are encrypted at rest, so compare after decrypting. Fine for hundreds of customers.
        var candidates = await db.Organisations.Where(o => o.AlertWhatsAppProtected != null).ToListAsync(ct).ConfigureAwait(false);
        return candidates.FirstOrDefault(o => WhatsAppAlertChannel.NormaliseNumber(fields.Unprotect(o.AlertWhatsAppProtected)) == from);
    }

    private static async Task<string> ReplyForAsync(AppDbContext db, Organisation org, string command, CancellationToken ct)
    {
        if (command is "STATUS" or "ALERTS")
        {
            var open = await db.Alerts.AsNoTracking().Where(a => a.OrganisationId == org.Id && a.ResolvedAt == null)
                .OrderByDescending(a => a.Severity).ThenByDescending(a => a.CreatedAt).Take(50).ToListAsync(ct).ConfigureAwait(false);
            var waiting = await db.FixJobs.CountAsync(j => j.OrganisationId == org.Id && j.Status == FixJobStatus.AwaitingApproval, ct).ConfigureAwait(false);
            if (open.Count == 0 && waiting == 0) return $"{org.Name}: no open alerts and no fixes waiting for approval.";
            var sb = new StringBuilder($"{org.Name}: {open.Count} open alert(s), {waiting} fix(es) waiting for approval.");
            foreach (var a in open.Take(3)) sb.Append('\n').Append("- ").Append(a.Severity).Append(": ").Append(a.Title);
            sb.Append("\nOpen the portal to see details and approve fixes.");
            return sb.ToString();
        }

        return $"Hi, this is {Brand.Name} for {org.Name}. Reply STATUS to see open alerts. For anything else, use the portal. Never send passwords here.";
    }

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

/// <summary>Remembers recent message ids so Meta's retries are answered only once.</summary>
public sealed class WhatsAppInboundLog
{
    private const int Capacity = 2000;
    private readonly ConcurrentDictionary<string, byte> _ids = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _order = new();

    public bool FirstTime(string id)
    {
        if (!_ids.TryAdd(id, 0)) return false;
        _order.Enqueue(id);
        while (_order.Count > Capacity && _order.TryDequeue(out var old)) _ids.TryRemove(old, out _);
        return true;
    }
}
