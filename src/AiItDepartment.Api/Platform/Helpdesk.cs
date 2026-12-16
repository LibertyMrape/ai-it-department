using AiItDepartment.Core.Fixes;
using Microsoft.EntityFrameworkCore;

namespace AiItDepartment.Api.Platform;

/// <summary>A kind of everyday IT problem staff raise, with a plain-language first answer.</summary>
public sealed record HelpTopic(string Id, string Name, string[] Keywords, string Reply, string[] Fixes, bool ApproverOnly = false);

public static class HelpTopics
{
    public static readonly IReadOnlyList<HelpTopic> All =
    [
        new("password", "Password or account locked", ["password", "locked out", "lockout", "can't log in", "cannot log in", "cant log in", "sign in", "login", "log in", "account", "2fa", "verification code", "mfa"],
            "Please do not send your password to anyone, including IT. Your practice's IT approver can reset your account from the portal and give you a temporary password that you change when you sign in. I've let them know.",
            [], ApproverOnly: true),
        new("printer", "Printer not printing", ["print", "printer", "spooler", "paper jam", "toner", "scanner"],
            "Check the printer is on, has paper, and shows no error light. If it is stuck on a job, the print queue can be restarted safely below. It needs your IT approver's OK because it affects everyone's printing.",
            [FixCatalogue.RestartPrintSpooler]),
        new("internet", "Internet slow or down", ["internet", "wifi", "wi-fi", "network", "slow", "no connection", "offline", "router", "connection"],
            "Try opening two different websites. If neither opens, check the router lights and restart it once. You can also refresh this computer's network address below, and the office agent will re-test the line.",
            [FixCatalogue.FlushDns, FixCatalogue.RenewIp]),
        new("website", "A website will not open", ["website", "site", "page", "browser", "dns", "can't reach", "cannot reach", "not loading", "won't open", "wont open"],
            "If other websites open, the problem is likely that one site. If none open, clearing the computer's website address cache below usually helps.",
            [FixCatalogue.FlushDns, FixCatalogue.SetPublicDns]),
        new("virus", "Possible virus or scam", ["virus", "malware", "hacked", "pop-up", "popup", "ransom", "phishing", "suspicious email", "scam", "encrypted files"],
            "Do not click anything else, and do not enter any passwords. Unplug the network cable or turn off Wi-Fi on this computer if files look locked or renamed. A virus scan can be started below, and your IT approver has been alerted.",
            [FixCatalogue.DefenderQuickScan]),
        new("clock", "Wrong time or certificate errors", ["clock", "time is wrong", "wrong time", "date", "certificate", "not secure", "ssl"],
            "Certificate warnings are often caused by the computer clock being wrong. Syncing the clock below fixes it in most cases.",
            [FixCatalogue.SyncClock]),
        new("disk", "Computer slow or out of space", ["disk", "storage", "space", "full", "slow computer", "computer is slow", "pc is slow", "freezing"],
            "Restart the computer if it has been on for days. Clearing old temporary files below is safe and frees space.",
            [FixCatalogue.ClearTempFiles]),
        new("email", "Email problem", ["email", "e-mail", "outlook", "gmail", "inbox", "mail"],
            "Check you can open your email in a web browser. If you can, the problem is the mail app on this computer. If a message looks like a scam, do not open its links. Your IT approver can follow up.",
            []),
    ];

    public static readonly HelpTopic Other = new("other", "Other question", [], "Thanks, your question has been passed to your practice's IT approver. You will see their answer here.", []);

    public static HelpTopic Classify(string message)
    {
        var text = (message ?? string.Empty).ToLowerInvariant();
        return All
            .Select(t => (Topic: t, Score: t.Keywords.Count(k => text.Contains(k, StringComparison.Ordinal))))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Topic)
            .FirstOrDefault() ?? Other;
    }

    public static HelpTopic Find(string id) => All.FirstOrDefault(t => t.Id == id) ?? Other;
}

public sealed class HelpException(string message) : Exception(message);

/// <summary>
/// "Ask IT": staff describe a problem in their own words and get a plain first answer and safe fixes to try.
/// Raising the same kind of issue again and again in a short time is flagged as suspicious, because it can mean
/// someone is probing for help desk weaknesses (for example repeated password reset requests), and the
/// practice's approvers get an instant alert.
/// </summary>
public sealed class HelpdeskService(AppDbContext db, AlertService alerts, AuditLog audit, TimeProvider clock, HelpdeskAi ai)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<HelpRequest> AskAsync(OrgUser user, string message, Guid? officeId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        message = (message ?? string.Empty).Trim();
        if (message.Length is < 3 or > 2000) throw new HelpException("Please describe the problem in 3 to 2000 characters.");
        if (officeId is { } oid && !await db.Offices.AnyAsync(o => o.Id == oid && o.OrganisationId == user.OrgId, ct).ConfigureAwait(false))
        {
            throw new HelpException("Office not found.");
        }

        var topic = HelpTopics.Classify(message);
        var org = user.Organisation;
        var windowStart = Now.AddMinutes(-Math.Clamp(org.RepeatWindowMinutes, 5, 24 * 60));
        var recent = await db.HelpRequests.CountAsync(h => h.OrganisationId == user.OrgId && h.UserId == user.Id && h.Topic == topic.Id && h.CreatedAt >= windowStart, ct).ConfigureAwait(false);
        var threshold = Math.Clamp(org.RepeatThreshold, 2, 50);
        var suspicious = recent + 1 >= threshold;

        // Account and sign-in answers stay on the fixed, reviewed wording: credentials are never left to a model.
        var aiReply = topic.ApproverOnly ? null : await ai.AnswerAsync(topic, message, org.Name, ct).ConfigureAwait(false);

        var request = new HelpRequest
        {
            OrganisationId = user.OrgId,
            UserId = user.Id,
            UserName = user.Name,
            OfficeId = officeId,
            Topic = topic.Id,
            Message = message,
            AutoReply = aiReply ?? topic.Reply,
            AiAnswered = aiReply is not null,
            SuggestedFixes = string.Join(',', topic.Fixes),
            Status = topic.Fixes.Length > 0 && !topic.ApproverOnly && topic.Id != "virus" ? HelpStatus.Answered : HelpStatus.Open,
            Suspicious = suspicious,
            CreatedAt = Now,
        };
        db.HelpRequests.Add(request);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await audit.WriteAsync(user.OrgId, "help.asked", $"{topic.Name}{(suspicious ? " (flagged as repeated)" : string.Empty)}", user.Id, user.Name, ct).ConfigureAwait(false);

        if (suspicious)
        {
            await alerts.RaiseAsync(user.OrgId, $"help:repeat:{user.Id}:{topic.Id}", AlertSeverity.Warning, "Suspicious repeated requests",
                $"{user.Name} raised '{topic.Name}' {recent + 1} times in {org.RepeatWindowMinutes} minutes. Check with them in person before resetting anything.", ct).ConfigureAwait(false);
            await audit.WriteAsync(user.OrgId, "help.suspicious", $"{user.Name}: {topic.Name} x{recent + 1}", user.Id, "system", ct).ConfigureAwait(false);
        }
        else if (topic.Id is "virus")
        {
            await alerts.RaiseAsync(user.OrgId, $"help:virus:{request.Id}", AlertSeverity.Critical, "Staff reported a possible virus or scam",
                $"{user.Name}: {Trim(message, 200)}", ct).ConfigureAwait(false);
        }
        else if (topic.ApproverOnly)
        {
            await alerts.RaiseAsync(user.OrgId, $"help:account:{request.Id}", AlertSeverity.Info, "Account help requested",
                $"{user.Name} needs help signing in. Reset their account from Team if you have confirmed it is them.", ct).ConfigureAwait(false);
        }

        return request;
    }

    public async Task<HelpRequest> RespondAsync(OrgUser approver, Guid id, string response, bool close, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(approver);
        if (!approver.IsApprover) throw new HelpException("Only the practice owner or IT approver can answer requests.");
        response = (response ?? string.Empty).Trim();
        if (response.Length > 2000) throw new HelpException("Keep the answer under 2000 characters.");
        var req = await db.HelpRequests.FirstOrDefaultAsync(h => h.Id == id && h.OrganisationId == approver.OrgId, ct).ConfigureAwait(false)
            ?? throw new HelpException("Request not found.");
        if (response.Length > 0)
        {
            req.Response = response;
            req.RespondedByName = approver.Name;
            req.Status = HelpStatus.Answered;
        }

        if (close)
        {
            req.Status = HelpStatus.Closed;
            req.ClosedAt = Now;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await audit.WriteAsync(approver.OrgId, close ? "help.closed" : "help.answered", $"{HelpTopics.Find(req.Topic).Name} from {req.UserName}", approver.Id, approver.Name, ct).ConfigureAwait(false);
        return req;
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}

/// <summary>Watches sign-in failures so that repeated attempts on an account raise an instant alert.</summary>
public sealed class SignInMonitor(AppDbContext db, AlertService alerts, AuditLog audit, TimeProvider clock)
{
    public const int FailuresBeforeAlert = 3;

    public async Task RecordFailureAsync(ApplicationUser user, bool lockedOut, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        await audit.WriteAsync(user.OrganisationId, lockedOut ? "auth.locked-out" : "auth.failed", $"Failed sign-in for {user.Email}", user.Id, "anonymous", ct).ConfigureAwait(false);
        var since = clock.GetUtcNow().UtcDateTime.AddMinutes(-30);
        var failures = await db.Audit.CountAsync(a => a.UserId == user.Id && (a.Action == "auth.failed" || a.Action == "auth.locked-out") && a.CreatedAt >= since, ct).ConfigureAwait(false);
        if (lockedOut || failures >= FailuresBeforeAlert)
        {
            await alerts.RaiseAsync(user.OrganisationId, $"auth:{user.Id}:failures", AlertSeverity.Warning, "Repeated failed sign-ins",
                $"{failures} failed sign-ins for {user.Email} in 30 minutes{(lockedOut ? "; the account is locked for 15 minutes" : string.Empty)}. If this was not them, someone may be guessing the password.", ct).ConfigureAwait(false);
        }
    }
}
