using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using AiItDepartment.Core;

namespace AiItDepartment.Api.Platform;

/// <summary>Sends an alert outside the portal (email, WhatsApp). Implementations must never throw for delivery failures.</summary>
public interface IAlertChannel
{
    string Name { get; }

    bool IsConfigured { get; }

    Task<bool> SendAsync(Organisation org, Alert alert, CancellationToken ct);

    /// <summary>Sends a harmless test message to the organisation's contact so an approver can check delivery.</summary>
    Task<ChannelSendResult> SendTestAsync(Organisation org, CancellationToken ct);
}

public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? User { get; set; }

    /// <summary>Supply through an environment variable or secret store (Smtp__Password), never appsettings.</summary>
    public string? Password { get; set; }

    public string? From { get; set; }
    public bool EnableSsl { get; set; } = true;
}

public sealed class EmailAlertChannel(IOptions<SmtpOptions> options, FieldProtector fields, ILogger<EmailAlertChannel> log) : IAlertChannel
{
    public string Name => "email";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.Host) && !string.IsNullOrWhiteSpace(options.Value.From);

    public async Task<bool> SendAsync(Organisation org, Alert alert, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(org);
        ArgumentNullException.ThrowIfNull(alert);
        var to = fields.Unprotect(org.AlertEmailProtected);
        if (!IsConfigured || !org.EmailAlerts || string.IsNullOrWhiteSpace(to)) return false;
        var o = options.Value;
        try
        {
            using var client = new SmtpClient(o.Host, o.Port) { EnableSsl = o.EnableSsl };
            if (!string.IsNullOrWhiteSpace(o.User))
            {
                client.Credentials = new System.Net.NetworkCredential(o.User, o.Password);
            }

            using var message = new MailMessage(o.From!, to, $"[{Brand.Name}] {alert.Severity}: {alert.Title}",
                $"{alert.Title}\n\n{alert.Detail}\n\nOpen your {Brand.Name} portal to see details and fixes.");
            await client.SendMailAsync(message, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or FormatException)
        {
            log.LogWarning(ex, "Email alert could not be sent for organisation {OrgId}", org.Id);
            return false;
        }
    }

    public async Task<ChannelSendResult> SendTestAsync(Organisation org, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(org);
        if (!IsConfigured) return new(Name, false, false, "Email is not set up on the server yet (Smtp__Host and Smtp__From).");
        var to = fields.Unprotect(org.AlertEmailProtected);
        if (string.IsNullOrWhiteSpace(to)) return new(Name, true, false, "Add an alert email in Settings first.");
        var o = options.Value;
        try
        {
            using var client = new SmtpClient(o.Host, o.Port) { EnableSsl = o.EnableSsl };
            if (!string.IsNullOrWhiteSpace(o.User))
            {
                client.Credentials = new System.Net.NetworkCredential(o.User, o.Password);
            }

            using var message = new MailMessage(o.From!, to, $"[{Brand.Name}] Test alert", $"Test alert for {org.Name}. If you can read this, email alerts work.");
            await client.SendMailAsync(message, ct).ConfigureAwait(false);
            return new(Name, true, true, "Sent.");
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or FormatException)
        {
            log.LogWarning(ex, "Test email could not be sent for organisation {OrgId}", org.Id);
            return new(Name, true, false, "The mail server did not accept it. Check the Smtp settings.");
        }
    }
}

public sealed class WhatsAppOptions
{
    /// <summary>Phone number id of a WhatsApp Business number (Meta's test number or a dedicated business SIM). Never a personal number.</summary>
    public string? PhoneNumberId { get; set; }

    /// <summary>Supply through an environment variable or secret store (WhatsApp__AccessToken), never appsettings.</summary>
    public string? AccessToken { get; set; }

    /// <summary>An approved message template, needed for business-initiated messages.</summary>
    public string TemplateName { get; set; } = "it_alert";

    public string TemplateLanguage { get; set; } = "en";

    /// <summary>True when the template has one body parameter for the alert text. Meta's ready-made "hello_world" test template has none.</summary>
    public bool TemplateHasBodyParameter { get; set; } = true;

    public string ApiVersion { get; set; } = "v21.0";

    /// <summary>The Meta app secret, used to check that webhook calls really come from Meta (WhatsApp__AppSecret). Without it the webhook is switched off.</summary>
    public string? AppSecret { get; set; }

    /// <summary>A random phrase you choose and also type into Meta's webhook settings (WhatsApp__VerifyToken).</summary>
    public string? VerifyToken { get; set; }
}

/// <summary>What happened when a message was handed to a channel. Error is safe to show an approver: it never holds the token or the full number.</summary>
public sealed record ChannelSendResult(string Channel, bool Configured, bool Sent, string Message);

/// <summary>Sends alerts through the WhatsApp Business Cloud API from the configured business number.</summary>
public sealed partial class WhatsAppAlertChannel(IOptions<WhatsAppOptions> options, IHttpClientFactory httpFactory, FieldProtector fields, ILogger<WhatsAppAlertChannel> log) : IAlertChannel
{
    public string Name => "whatsapp";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.PhoneNumberId) && !string.IsNullOrWhiteSpace(options.Value.AccessToken);

    [GeneratedRegex(@"^\+?[1-9]\d{7,14}$")]
    private static partial Regex E164();

    /// <summary>Returns digits only (WhatsApp format) or null when the number is not a valid international number.</summary>
    public static string? NormaliseNumber(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var s = input.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
        return E164().IsMatch(s) ? s.TrimStart('+') : null;
    }

    public static string Mask(string? number) => string.IsNullOrEmpty(number) || number.Length < 4 ? "****" : new string('*', number.Length - 4) + number[^4..];

    public async Task<bool> SendAsync(Organisation org, Alert alert, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(org);
        ArgumentNullException.ThrowIfNull(alert);
        var to = fields.Unprotect(org.AlertWhatsAppProtected);
        if (!IsConfigured || !org.WhatsAppAlerts || string.IsNullOrWhiteSpace(to)) return false;
        if (!SubscriptionPlans.For(org.Plan).WhatsAppAlerts) return false;
        var (ok, _) = await SendTemplateAsync(to, $"{alert.Severity}: {alert.Title}. {alert.Detail}", ct).ConfigureAwait(false);
        return ok;
    }

    /// <summary>Sends a test message to the organisation's WhatsApp contact, whether or not alerts are switched on yet.</summary>
    public async Task<ChannelSendResult> SendTestAsync(Organisation org, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(org);
        if (!IsConfigured) return new(Name, false, false, "WhatsApp is not set up on the server yet (WhatsApp__PhoneNumberId and WhatsApp__AccessToken).");
        if (!SubscriptionPlans.For(org.Plan).WhatsAppAlerts) return new(Name, true, false, "WhatsApp alerts come with the Practice and Group plans.");
        var to = fields.Unprotect(org.AlertWhatsAppProtected);
        if (string.IsNullOrWhiteSpace(to)) return new(Name, true, false, "Add a WhatsApp number in Settings first.");
        var (ok, error) = await SendTemplateAsync(to, $"Test alert from {Brand.Name} for {org.Name}. If you can read this, WhatsApp alerts work.", ct).ConfigureAwait(false);
        return new(Name, true, ok, ok ? $"Sent to {Mask(to)}." : $"WhatsApp did not accept it: {error}");
    }

    /// <summary>Business-initiated message: must use an approved template.</summary>
    public Task<(bool Ok, string? Error)> SendTemplateAsync(string to, string text, CancellationToken ct)
    {
        var o = options.Value;
        if (text.Length > 900) text = text[..900];
        object template = o.TemplateHasBodyParameter
            ? new
            {
                name = o.TemplateName,
                language = new { code = o.TemplateLanguage },
                components = new[] { new { type = "body", parameters = new[] { new { type = "text", text } } } },
            }
            : new { name = o.TemplateName, language = new { code = o.TemplateLanguage } };
        return PostAsync(to, new { messaging_product = "whatsapp", to, type = "template", template }, ct);
    }

    /// <summary>Free text. WhatsApp only delivers it within 24 hours of the person's last message to the business number.</summary>
    public Task<(bool Ok, string? Error)> SendTextAsync(string to, string text, CancellationToken ct)
    {
        if (text.Length > 1500) text = text[..1500];
        return PostAsync(to, new { messaging_product = "whatsapp", to, type = "text", text = new { body = text, preview_url = false } }, ct);
    }

    private async Task<(bool Ok, string? Error)> PostAsync(string to, object payload, CancellationToken ct)
    {
        var o = options.Value;
        if (!IsConfigured) return (false, "WhatsApp is not set up on the server.");
        try
        {
            using var client = httpFactory.CreateClient("whatsapp");
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"https://graph.facebook.com/{Uri.EscapeDataString(o.ApiVersion)}/{Uri.EscapeDataString(o.PhoneNumberId!)}/messages"))
            {
                Content = JsonContent.Create(payload),
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", o.AccessToken);
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return (true, null);
            var error = await ReadErrorAsync(response, ct).ConfigureAwait(false);
            if (log.IsEnabled(LogLevel.Warning)) log.LogWarning("WhatsApp message to {Number} failed with {Status}: {Error}", Mask(to), (int)response.StatusCode, error);
            return (false, error);
        }
        catch (HttpRequestException ex)
        {
            log.LogWarning(ex, "WhatsApp message to {Number} failed", Mask(to));
            return (false, "could not reach WhatsApp.");
        }
    }

    /// <summary>Pulls Meta's own error text (for example "Recipient phone number not in allowed list") without echoing anything else.</summary>
    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var doc = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.TryGetProperty("error", out var e))
            {
                var code = e.TryGetProperty("code", out var c) ? c.ToString() : "?";
                var msg = e.TryGetProperty("message", out var m) ? m.GetString() : null;
                var hint = code switch
                {
                    "131030" => " Add this number as a recipient on the test number in Meta's WhatsApp setup page.",
                    "190" => " The access token has expired; make a new one in Meta's app dashboard.",
                    "132001" => " The message template does not exist for this number; for the test number use hello_world.",
                    _ => string.Empty,
                };
                var text = $"{msg} (code {code}).{hint}";
                return text.Length > 300 ? text[..300] : text;
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }

        return $"HTTP {(int)response.StatusCode}.";
    }
}

/// <summary>Raises, de-duplicates and resolves alerts, and pushes new ones to the organisation's channels straight away.</summary>
public sealed class AlertService(AppDbContext db, IEnumerable<IAlertChannel> channels, AuditLog audit)
{
    /// <summary>Raises an alert unless one with the same key is already open. Returns the alert and whether it is new.</summary>
    public async Task<(Alert Alert, bool Created)> RaiseAsync(Guid orgId, string key, AlertSeverity severity, string title, string detail, CancellationToken ct = default)
    {
        var open = await db.Alerts.FirstOrDefaultAsync(a => a.OrganisationId == orgId && a.Key == key && a.ResolvedAt == null, ct).ConfigureAwait(false);
        if (open is not null)
        {
            open.Detail = detail;
            open.Severity = (AlertSeverity)Math.Max((int)open.Severity, (int)severity);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return (open, false);
        }

        var alert = new Alert { OrganisationId = orgId, Key = key, Severity = severity, Title = title, Detail = detail };
        db.Alerts.Add(alert);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await NotifyAsync(alert, ct).ConfigureAwait(false);
        return (alert, true);
    }

    public async Task ResolveAsync(Guid orgId, string key, string by, CancellationToken ct = default)
    {
        var open = await db.Alerts.Where(a => a.OrganisationId == orgId && a.Key == key && a.ResolvedAt == null).ToListAsync(ct).ConfigureAwait(false);
        foreach (var a in open)
        {
            a.ResolvedAt = DateTime.UtcNow;
            a.ResolvedBy = by;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Resolves open alerts under <paramref name="prefix"/> whose keys are not in <paramref name="stillPresent"/>.</summary>
    public async Task ResolveMissingAsync(Guid orgId, string prefix, IReadOnlyCollection<string> stillPresent, string by, CancellationToken ct = default)
    {
        var open = await db.Alerts.Where(a => a.OrganisationId == orgId && a.ResolvedAt == null && a.Key.StartsWith(prefix)).ToListAsync(ct).ConfigureAwait(false);
        foreach (var a in open.Where(a => !stillPresent.Contains(a.Key)))
        {
            a.ResolvedAt = DateTime.UtcNow;
            a.ResolvedBy = by;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private async Task NotifyAsync(Alert alert, CancellationToken ct)
    {
        if (alert.Severity < AlertSeverity.Warning) return;
        var org = await db.Organisations.FirstOrDefaultAsync(o => o.Id == alert.OrganisationId, ct).ConfigureAwait(false);
        if (org is null) return;
        foreach (var channel in channels.Where(c => c.IsConfigured))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            bool sent;
            try
            {
                sent = await channel.SendAsync(org, alert, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                sent = false;
            }

            if (sent)
            {
                await audit.WriteAsync(org.Id, "alert.notified", $"{channel.Name}: {alert.Title}", actor: "system", ct: ct).ConfigureAwait(false);
            }
        }
    }
}
