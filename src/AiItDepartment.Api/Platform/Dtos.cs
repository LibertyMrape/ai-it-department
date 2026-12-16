namespace AiItDepartment.Api.Platform;

public sealed record RegisterRequest(string OrganisationName, string? Sector, int? StaffCount, string FullName, string Email, string Password);

public sealed record LoginRequest(string Email, string Password);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record ProfileUpdate(
    string Name,
    string? Sector,
    int? StaffCount,
    string? AlertEmail,
    string? AlertWhatsApp,
    bool EmailAlerts,
    bool WhatsAppAlerts,
    bool RestrictStaffToPremises,
    bool RestrictApproversToPremises,
    string? AllowedNetworks,
    int RepeatThreshold,
    int RepeatWindowMinutes);

public sealed record SiteRequest(string Domain, ScanFrequency Frequency = ScanFrequency.Daily);

public sealed record OfficeRequest(string Name, double? ExpectedDownMbps);

public sealed record FixRequestBody(Guid OfficeId, string FixId, string? Reason);

public sealed record HelpAskRequest(string Message, Guid? OfficeId);

public sealed record AssistantRequest(string Message);

public sealed record HelpRespondRequest(string? Response, bool Close);

public sealed record TeamAddRequest(string FullName, string Email, OrgRole Role);

public sealed record TeamRoleRequest(OrgRole Role);

public sealed record ComplianceUpdate(Dictionary<string, bool> Answers);

public sealed record PlanChangeRequest(PlanTier Plan);

public sealed record DeleteOrganisationRequest(string ConfirmName);

public sealed record SubscriptionUpdate(SubscriptionStatus? Status, PlanTier? Plan, DateTime? TrialEndsAt);
