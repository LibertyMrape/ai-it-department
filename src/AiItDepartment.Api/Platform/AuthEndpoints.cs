using System.Net.Mail;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AiItDepartment.Api.Platform;

public static class AuthEndpoints
{
    public const string InvalidLogin = "Email or password is incorrect.";

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").AddEndpointFilter<ValidateAntiforgery>().RequireRateLimiting("auth");

        // The SPA reads this token and sends it back in the X-CSRF-TOKEN header on every change.
        auth.MapGet("/csrf", (HttpContext ctx, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(ctx);
            return Results.Ok(new { token = tokens.RequestToken, header = tokens.HeaderName });
        });

        auth.MapPost("/register", async (RegisterRequest req, AppDbContext db, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
            IOptions<PlatformOptions> platform, AuditLog audit, TimeProvider clock, CancellationToken ct) =>
        {
            if (!platform.Value.AllowSignup) return Results.Json(new ApiError("New sign-ups are closed. Contact your provider."), statusCode: 403);
            var error = Validate.Name(req.OrganisationName, "Practice name") ?? Validate.Name(req.FullName, "Your name") ?? Validate.Email(req.Email);
            if (error is not null) return Results.BadRequest(new ApiError(error));
            if (req.StaffCount is < 1 or > 5000) return Results.BadRequest(new ApiError("Staff count must be between 1 and 5000."));

            var now = clock.GetUtcNow().UtcDateTime;
            var org = new Organisation
            {
                Name = req.OrganisationName.Trim(),
                Sector = Validate.Trim(req.Sector, 80) ?? string.Empty,
                StaffCount = req.StaffCount ?? 0,
                CreatedAt = now,
                TrialEndsAt = now.AddDays(platform.Value.TrialDays),
            };
            var user = new ApplicationUser { UserName = req.Email.Trim(), Email = req.Email.Trim(), FullName = req.FullName.Trim(), Role = OrgRole.Owner, OrganisationId = org.Id, CreatedAt = now };

            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            db.Organisations.Add(org);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            var created = await users.CreateAsync(user, req.Password ?? string.Empty).ConfigureAwait(false);
            if (!created.Succeeded)
            {
                // Don't reveal whether an email is already registered beyond what Identity's message says.
                return Results.BadRequest(new ApiError(string.Join(" ", created.Errors.Select(e => e.Description))));
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            await audit.WriteAsync(org.Id, "org.created", org.Name, user.Id, user.FullName, ct).ConfigureAwait(false);
            await signIn.SignInAsync(user, isPersistent: false).ConfigureAwait(false);
            return Results.Ok(new { organisationId = org.Id });
        });

        auth.MapPost("/login", async (LoginRequest req, HttpContext ctx, AppDbContext db, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
            SignInMonitor monitor, AuditLog audit, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrEmpty(req.Password) || req.Password.Length > 200)
            {
                return Results.BadRequest(new ApiError(InvalidLogin));
            }

            var user = await users.FindByEmailAsync(req.Email.Trim()).ConfigureAwait(false);
            if (user is null)
            {
                await audit.WriteAsync(null, "auth.failed", "Unknown email", actor: "anonymous", ct: ct).ConfigureAwait(false);
                return Results.BadRequest(new ApiError(InvalidLogin));
            }

            var org = await db.Organisations.FirstOrDefaultAsync(o => o.Id == user.OrganisationId, ct).ConfigureAwait(false);
            if (org is null) return Results.BadRequest(new ApiError(InvalidLogin));

            var result = await signIn.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                await monitor.RecordFailureAsync(user, result.IsLockedOut, ct).ConfigureAwait(false);
                return Results.BadRequest(new ApiError(result.IsLockedOut
                    ? "Too many attempts. This account is locked for 15 minutes. Your practice's IT approver has been alerted."
                    : InvalidLogin));
            }

            // Premises check only after the password is right, so the message doesn't help someone guessing accounts.
            if (!PremisesNetwork.IsAllowed(org, user.Role, ctx.Connection.RemoteIpAddress))
            {
                await audit.WriteAsync(org.Id, "auth.blocked-offsite", "Sign-in from outside the practice network", user.Id, user.FullName, ct).ConfigureAwait(false);
                return Results.Json(new ApiError(PremisesNetwork.BlockedMessage), statusCode: StatusCodes.Status403Forbidden);
            }

            await signIn.SignInAsync(user, isPersistent: false).ConfigureAwait(false);
            await audit.WriteAsync(org.Id, "auth.signed-in", "Signed in", user.Id, user.FullName, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        });

        auth.MapDemo();

        auth.MapPost("/logout", async (HttpContext ctx, SignInManager<ApplicationUser> signIn) =>
        {
            await signIn.SignOutAsync().ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        });

        auth.MapPost("/change-password", async (ChangePasswordRequest req, HttpContext ctx, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, AuditLog audit, CancellationToken ct) =>
        {
            var user = await users.GetUserAsync(ctx.User).ConfigureAwait(false);
            if (user is null) return Results.Unauthorized();
            var r = await users.ChangePasswordAsync(user, req.CurrentPassword ?? string.Empty, req.NewPassword ?? string.Empty).ConfigureAwait(false);
            if (!r.Succeeded) return Results.BadRequest(new ApiError(string.Join(" ", r.Errors.Select(e => e.Description))));
            await signIn.RefreshSignInAsync(user).ConfigureAwait(false);
            await audit.WriteAsync(user.OrganisationId, "auth.password-changed", "Changed own password", user.Id, user.FullName, ct).ConfigureAwait(false);
            return Results.Ok(new { ok = true });
        }).RequireAuthorization();
    }
}

internal static class Validate
{
    public static string? Trim(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();

    public static string? Name(string? s, string label) =>
        string.IsNullOrWhiteSpace(s) || s.Trim().Length is < 2 or > 120 ? $"{label} must be 2 to 120 characters." :
        s.Any(char.IsControl) ? $"{label} contains characters that are not allowed." : null;

    public static string? Email(string? s)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Length > 254) return "Enter a valid email address.";
        return MailAddress.TryCreate(s.Trim(), out var m) && m.Address == s.Trim() && m.Host.Contains('.', StringComparison.Ordinal) ? null : "Enter a valid email address.";
    }
}
