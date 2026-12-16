using System.Text.Json;
using AiItDepartment.Core.Fixes;
using AiItDepartment.Core.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AiItDepartment.Api.Platform;

public sealed class FixException(string message) : Exception(message);

/// <summary>
/// The one-click fix workflow. Staff ask for a fix in plain words; low-risk fixes queue straight away; anything
/// needing admin rights waits for the practice's owner or IT approver (just-in-time approval). The office agent's
/// own service account does the privileged work, so no password is ever asked for, shown or stored.
/// </summary>
public sealed class FixService(AppDbContext db, AuditLog audit, AlertService alerts, FieldProtector fields, IOptions<MonitoringOptions> options, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<FixJob> RequestAsync(OrgUser user, Guid officeId, string fixId, string? reason, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var office = await db.Offices.FirstOrDefaultAsync(o => o.Id == officeId && o.OrganisationId == user.OrgId && o.RevokedAt == null, ct).ConfigureAwait(false)
            ?? throw new FixException("Office not found.");
        var platform = FixCatalogue.ParsePlatform(office.Os);
        var fix = FixCatalogue.Find(FixCatalogue.ForPlatform(fixId, platform));
        if (fix is null || fix.Id == FixCatalogue.RestoreDns)
        {
            throw new FixException("That fix is not in the approved list.");
        }

        if (platform != FixPlatforms.None && !fix.Platforms.HasFlag(platform))
        {
            throw new FixException("That fix does not apply to the computer in this office.");
        }

        var busy = await db.FixJobs.AnyAsync(j => j.OfficeId == office.Id && j.FixId == fix.Id &&
            (j.Status == FixJobStatus.AwaitingApproval || j.Status == FixJobStatus.Queued || j.Status == FixJobStatus.Dispatched), ct).ConfigureAwait(false);
        if (busy)
        {
            throw new FixException("This fix is already waiting or running for this office.");
        }

        var job = NewJob(user, office, fix, reason);
        db.FixJobs.Add(job);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await audit.WriteAsync(user.OrgId, "fix.requested", $"{fix.Title} for {office.Name} ({job.Status})", user.Id, user.Name, ct).ConfigureAwait(false);
        if (job.Status == FixJobStatus.AwaitingApproval)
        {
            await alerts.RaiseAsync(user.OrgId, $"fix:{job.Id}:approval", AlertSeverity.Warning, "A fix is waiting for your approval",
                $"{user.Name} asked to '{fix.Title}' on {office.Name}. Approve or reject it in the portal.", ct).ConfigureAwait(false);
        }

        return job;
    }

    private FixJob NewJob(OrgUser user, Office office, FixDefinition fix, string? reason)
    {
        // An approver's own request is their approval; staff requests for admin-level fixes wait.
        var autoApprove = !fix.NeedsApproval || user.IsApprover;
        return new FixJob
        {
            OrganisationId = user.OrgId,
            OfficeId = office.Id,
            FixId = fix.Id,
            Status = autoApprove ? FixJobStatus.Queued : FixJobStatus.AwaitingApproval,
            RequestedById = user.Id,
            RequestedByName = user.Name,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()[..Math.Min(reason.Trim().Length, 300)],
            DecidedById = autoApprove && fix.NeedsApproval ? user.Id : null,
            DecidedByName = autoApprove && fix.NeedsApproval ? user.Name : null,
            DecidedAt = autoApprove && fix.NeedsApproval ? Now : null,
            CreatedAt = Now,
            ExpiresAt = Now.AddHours(options.Value.FixExpiryHours),
        };
    }

    public async Task<FixJob> DecideAsync(OrgUser approver, Guid jobId, bool approve, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(approver);
        if (!approver.IsApprover) throw new FixException("Only the practice owner or IT approver can approve fixes.");
        var job = await db.FixJobs.FirstOrDefaultAsync(j => j.Id == jobId && j.OrganisationId == approver.OrgId, ct).ConfigureAwait(false)
            ?? throw new FixException("Fix request not found.");
        if (job.Status != FixJobStatus.AwaitingApproval) throw new FixException("This fix is no longer waiting for approval.");
        if (job.ExpiresAt < Now) throw new FixException("This request has expired. Ask for the fix again.");

        job.Status = approve ? FixJobStatus.Queued : FixJobStatus.Rejected;
        job.DecidedById = approver.Id;
        job.DecidedByName = approver.Name;
        job.DecidedAt = Now;
        if (!approve) job.CompletedAt = Now;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await alerts.ResolveAsync(approver.OrgId, $"fix:{job.Id}:approval", approver.Name, ct).ConfigureAwait(false);
        await audit.WriteAsync(approver.OrgId, approve ? "fix.approved" : "fix.rejected", $"{Title(job.FixId)} requested by {job.RequestedByName}", approver.Id, approver.Name, ct).ConfigureAwait(false);
        return job;
    }

    public async Task<FixJob> CancelAsync(OrgUser user, Guid jobId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var job = await db.FixJobs.FirstOrDefaultAsync(j => j.Id == jobId && j.OrganisationId == user.OrgId, ct).ConfigureAwait(false)
            ?? throw new FixException("Fix request not found.");
        if (job.RequestedById != user.Id && !user.IsApprover) throw new FixException("Only the person who asked, or an approver, can cancel this.");
        if (job.Status is not (FixJobStatus.AwaitingApproval or FixJobStatus.Queued)) throw new FixException("This fix has already started or finished.");
        job.Status = FixJobStatus.Cancelled;
        job.CompletedAt = Now;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await alerts.ResolveAsync(user.OrgId, $"fix:{job.Id}:approval", user.Name, ct).ConfigureAwait(false);
        await audit.WriteAsync(user.OrgId, "fix.cancelled", Title(job.FixId), user.Id, user.Name, ct).ConfigureAwait(false);
        return job;
    }

    /// <summary>Creates an undo job from the rollback data the agent saved. Undo always needs an approver.</summary>
    public async Task<FixJob> UndoAsync(OrgUser user, Guid jobId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.IsApprover) throw new FixException("Only the practice owner or IT approver can undo a fix.");
        var job = await db.FixJobs.FirstOrDefaultAsync(j => j.Id == jobId && j.OrganisationId == user.OrgId, ct).ConfigureAwait(false)
            ?? throw new FixException("Fix request not found.");
        if (job.Status != FixJobStatus.Succeeded || job.RollbackProtected is null || job.FixId != FixCatalogue.SetPublicDns)
        {
            throw new FixException("This fix cannot be undone.");
        }

        var undo = new FixJob
        {
            OrganisationId = user.OrgId,
            OfficeId = job.OfficeId,
            FixId = FixCatalogue.RestoreDns,
            Status = FixJobStatus.Queued,
            RequestedById = user.Id,
            RequestedByName = user.Name,
            DecidedById = user.Id,
            DecidedByName = user.Name,
            DecidedAt = Now,
            Reason = "Undo of an earlier fix",
            ParametersProtected = job.RollbackProtected,
            UndoOfJobId = job.Id,
            CreatedAt = Now,
            ExpiresAt = Now.AddHours(options.Value.FixExpiryHours),
        };
        db.FixJobs.Add(undo);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await audit.WriteAsync(user.OrgId, "fix.undo-requested", Title(job.FixId), user.Id, user.Name, ct).ConfigureAwait(false);
        return undo;
    }

    /// <summary>Hands approved jobs to the office's agent.</summary>
    public async Task<IReadOnlyList<AgentJob>> DispatchAsync(Office office, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(office);
        var jobs = await db.FixJobs.Where(j => j.OfficeId == office.Id && j.Status == FixJobStatus.Queued).OrderBy(j => j.CreatedAt).Take(5).ToListAsync(ct).ConfigureAwait(false);
        var result = new List<AgentJob>();
        foreach (var j in jobs.Where(j => j.ExpiresAt >= Now))
        {
            j.Status = FixJobStatus.Dispatched;
            j.DispatchedAt = Now;
            var p = fields.Unprotect(j.ParametersProtected);
            result.Add(new AgentJob(j.Id, j.FixId, p is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(p)));
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return result;
    }

    public async Task<FixJob> CompleteAsync(Office office, Guid jobId, AgentJobResult result, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(office);
        ArgumentNullException.ThrowIfNull(result);
        var job = await db.FixJobs.FirstOrDefaultAsync(j => j.Id == jobId && j.OfficeId == office.Id, ct).ConfigureAwait(false)
            ?? throw new FixException("Job not found.");
        if (job.Status != FixJobStatus.Dispatched) throw new FixException("This job is not running.");

        job.Status = Enum.TryParse<FixOutcomeStatus>(result.Status, ignoreCase: true, out var s) ? s switch
        {
            FixOutcomeStatus.Succeeded => FixJobStatus.Succeeded,
            FixOutcomeStatus.NeedsElevation => FixJobStatus.NeedsElevation,
            FixOutcomeStatus.NotSupported => FixJobStatus.NotSupported,
            FixOutcomeStatus.Refused => FixJobStatus.Refused,
            _ => FixJobStatus.Failed,
        } : FixJobStatus.Failed;
        job.ResultMessage = result.Message.Length > 1000 ? result.Message[..1000] : result.Message;
        job.CompletedAt = Now;
        if (job.Status == FixJobStatus.Succeeded && result.RollbackData is { Count: > 0 and <= 10 } rb && job.FixId == FixCatalogue.SetPublicDns)
        {
            job.RollbackProtected = fields.Protect(JsonSerializer.Serialize(rb));
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await audit.WriteAsync(office.OrganisationId, "fix.completed", $"{Title(job.FixId)} on {office.Name}: {job.Status}", actor: $"agent:{office.Name}", ct: ct).ConfigureAwait(false);
        if (job.Status is FixJobStatus.Failed or FixJobStatus.NeedsElevation)
        {
            await alerts.RaiseAsync(office.OrganisationId, $"fix:{job.Id}:failed", AlertSeverity.Warning, $"Fix did not complete on {office.Name}",
                $"{Title(job.FixId)}: {job.ResultMessage}", ct).ConfigureAwait(false);
        }

        return job;
    }

    public static string Title(string fixId) => FixCatalogue.Find(fixId)?.Title ?? fixId;
}
