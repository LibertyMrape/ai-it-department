using Microsoft.AspNetCore.Identity;

namespace AiItDepartment.Api.Platform;

/// <summary>What a person may do inside their organisation. Higher values include the lower ones.</summary>
public enum OrgRole
{
    /// <summary>Staff: sees results, can request fixes. Never gets admin rights.</summary>
    Member = 0,

    /// <summary>The practice's designated IT approver: approves fixes that need admin rights, manages sites and offices.</summary>
    ItApprover = 1,

    /// <summary>Owner: everything, including team, billing, data export and deletion.</summary>
    Owner = 2,
}

public enum PlanTier
{
    Starter = 0,
    Practice = 1,
    Group = 2,
}

public enum SubscriptionStatus
{
    Trial = 0,
    Active = 1,
    PastDue = 2,
    Cancelled = 3,
}

public enum ScanFrequency
{
    Daily = 0,
    Weekly = 1,
}

public enum CheckKind
{
    WebsiteSecurity = 0,
    OfficeNetwork = 1,
    SecurityChecklist = 2,
    DataProtection = 3,
}

public enum AlertSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2,
}

public enum FixJobStatus
{
    AwaitingApproval = 0,
    Queued = 1,
    Dispatched = 2,
    Succeeded = 3,
    Failed = 4,
    NeedsElevation = 5,
    Rejected = 6,
    Expired = 7,
    Cancelled = 8,
    NotSupported = 9,
    Refused = 10,
}

public sealed class ApplicationUser : IdentityUser
{
    public Guid OrganisationId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public OrgRole Role { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Organisation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Sector { get; set; } = string.Empty;
    public int StaffCount { get; set; }
    public PlanTier Plan { get; set; } = PlanTier.Practice;
    public PlanTier? RequestedPlan { get; set; }
    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Trial;
    public DateTime TrialEndsAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Encrypted at rest with ASP.NET Core Data Protection.</summary>
    public string? AlertEmailProtected { get; set; }

    /// <summary>Encrypted at rest. Must be a business number, never someone's personal line.</summary>
    public string? AlertWhatsAppProtected { get; set; }

    public bool EmailAlerts { get; set; }
    public bool WhatsAppAlerts { get; set; }

    /// <summary>When on, staff (members) can only sign in and use the portal from <see cref="AllowedNetworks"/>.</summary>
    public bool RestrictStaffToPremises { get; set; }

    /// <summary>When on, the premises rule also applies to IT approvers. Owners are never locked out.</summary>
    public bool RestrictApproversToPremises { get; set; }

    /// <summary>Comma-separated public IP addresses or CIDR ranges of the practice's internet connections.</summary>
    public string AllowedNetworks { get; set; } = string.Empty;

    /// <summary>How many times one person may raise the same kind of issue in <see cref="RepeatWindowMinutes"/> before it is flagged.</summary>
    public int RepeatThreshold { get; set; } = 3;

    public int RepeatWindowMinutes { get; set; } = 60;

    /// <summary>The read-only sample practice behind the "View demo" button.</summary>
    public bool IsDemo { get; set; }
}

public sealed class MonitoredSite
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganisationId { get; set; }
    public string Domain { get; set; } = string.Empty;
    public ScanFrequency Frequency { get; set; } = ScanFrequency.Daily;
    public DateTime NextScanAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastScanAt { get; set; }
    public string? LastGrade { get; set; }
    public double? LastScore { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Office
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganisationId { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>SHA-256 of the agent token. The token itself is shown once and never stored.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>Last 4 characters, so staff can tell tokens apart.</summary>
    public string TokenHint { get; set; } = string.Empty;

    public double? ExpectedDownMbps { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastSeenAt { get; set; }
    public string? LastVerdict { get; set; }
    public string? Hostname { get; set; }
    public string? Os { get; set; }
    public string? AgentVersion { get; set; }
    public string SupportedFixes { get; set; } = string.Empty;

    /// <summary>The internet address the agent reports from: offered as the premises network.</summary>
    public string? LastPublicIp { get; set; }

    public DateTime? RevokedAt { get; set; }
}

public sealed class CheckRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganisationId { get; set; }
    public CheckKind Kind { get; set; }
    public string Subject { get; set; } = string.Empty;
    public Guid? SiteId { get; set; }
    public Guid? OfficeId { get; set; }
    public double? Score { get; set; }
    public string? Grade { get; set; }
    public string? Verdict { get; set; }
    public double? DownloadMbps { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string ReportJson { get; set; } = string.Empty;

    /// <summary>manual, scheduled or agent.</summary>
    public string Source { get; set; } = "manual";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Alert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganisationId { get; set; }
    public AlertSeverity Severity { get; set; }

    /// <summary>De-duplication key: one open alert per problem.</summary>
    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    public string? ResolvedBy { get; set; }
}

public sealed class ComplianceState
{
    public Guid OrganisationId { get; set; }
    public string Framework { get; set; } = string.Empty;
    public string AnswersJson { get; set; } = "{}";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? UpdatedBy { get; set; }
}

public sealed class FixJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganisationId { get; set; }
    public Guid OfficeId { get; set; }
    public string FixId { get; set; } = string.Empty;
    public FixJobStatus Status { get; set; }
    public string RequestedById { get; set; } = string.Empty;
    public string RequestedByName { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? DecidedById { get; set; }
    public string? DecidedByName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? DecidedAt { get; set; }
    public DateTime? DispatchedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? ResultMessage { get; set; }

    /// <summary>Encrypted JSON parameters (only used to undo an earlier fix).</summary>
    public string? ParametersProtected { get; set; }

    /// <summary>Encrypted JSON the agent returned so this fix can be undone.</summary>
    public string? RollbackProtected { get; set; }

    public Guid? UndoOfJobId { get; set; }
}

public sealed class AuditEntry
{
    public long Id { get; set; }
    public Guid? OrganisationId { get; set; }
    public string? UserId { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string? Ip { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum HelpStatus
{
    Open = 0,
    Answered = 1,
    Closed = 2,
}

/// <summary>A question a staff member asked IT from the portal.</summary>
public sealed class HelpRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganisationId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public Guid? OfficeId { get; set; }
    public string Topic { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string AutoReply { get; set; } = string.Empty;
    public string SuggestedFixes { get; set; } = string.Empty;

    /// <summary>The first answer was written by the AI model (false: the standard answer for the topic).</summary>
    public bool AiAnswered { get; set; }
    public HelpStatus Status { get; set; }

    /// <summary>Raised the same kind of issue too often in a short time.</summary>
    public bool Suspicious { get; set; }

    public string? Response { get; set; }
    public string? RespondedByName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAt { get; set; }
}
