namespace AiItDepartment.Api.Platform;

/// <summary>Bound from the "Platform" configuration section.</summary>
public sealed class PlatformOptions
{
    /// <summary>Emails of the service provider's own staff, who see every client in the provider console.</summary>
    public List<string> AdminEmails { get; set; } = [];

    /// <summary>Public base URL, used in the agent install command shown to customers.</summary>
    public string PublicUrl { get; set; } = "https://localhost:5001";

    /// <summary>Allow new organisations to sign up themselves (on for pilots; switch off to invite-only).</summary>
    public bool AllowSignup { get; set; } = true;

    public int TrialDays { get; set; } = 30;

    /// <summary>Show a "View demo" button that signs visitors in to a read-only sample practice.</summary>
    public bool DemoEnabled { get; set; }
}

/// <summary>Bound from the "Monitoring" configuration section.</summary>
public sealed class MonitoringOptions
{
    /// <summary>Runs the background scheduler. Tests switch it off and drive the scheduler directly.</summary>
    public bool Enabled { get; set; } = true;

    public int TickSeconds { get; set; } = 60;

    /// <summary>How often office agents report. Used for offline detection and uptime in reports.</summary>
    public int AgentIntervalSeconds { get; set; } = 900;

    public int OfflineAfterMinutes { get; set; } = 45;

    /// <summary>Check history and resolved alerts older than this are deleted (data minimisation).</summary>
    public int RetentionMonths { get; set; } = 24;

    public int AuditRetentionMonths { get; set; } = 36;

    /// <summary>Fix requests nobody approves or runs within this time expire.</summary>
    public int FixExpiryHours { get; set; } = 24;
}
