using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AiItDepartment.Api.Platform;

/// <summary>The signed-in person and their organisation, loaded fresh from the database on every request.</summary>
public sealed class OrgUser
{
    public const string ItemKey = "aiit.orguser";

    public required ApplicationUser User { get; init; }
    public required Organisation Organisation { get; init; }
    public bool IsPlatformAdmin { get; init; }

    public string Id => User.Id;
    public Guid OrgId => Organisation.Id;
    public string Name => string.IsNullOrWhiteSpace(User.FullName) ? User.Email ?? User.Id : User.FullName;
    public OrgRole Role => User.Role;
    public bool IsApprover => Role >= OrgRole.ItApprover;

    /// <summary>Minimal API binding: the value is set by <see cref="OrgUserMiddleware"/>.</summary>
    public static ValueTask<OrgUser?> BindAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ValueTask.FromResult(context.Items[ItemKey] as OrgUser);
    }
}

/// <summary>Office network rules: staff can be limited to the practice's own internet connection.</summary>
public static class PremisesNetwork
{
    public static IReadOnlyList<IPNetwork> Parse(string? list, out List<string> invalid)
    {
        invalid = [];
        var result = new List<IPNetwork>();
        foreach (var raw in (list ?? string.Empty).Split([',', '\n', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPNetwork.TryParse(raw, out var net))
            {
                result.Add(net);
            }
            else if (IPAddress.TryParse(raw, out var ip))
            {
                result.Add(new IPNetwork(ip, ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128));
            }
            else
            {
                invalid.Add(raw);
            }
        }

        return result;
    }

    public static bool Contains(string? list, IPAddress? ip)
    {
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return Parse(list, out _).Any(n => n.Contains(ip));
    }

    /// <summary>Whether this person may use the portal from this address.</summary>
    public static bool IsAllowed(Organisation org, OrgRole role, IPAddress? ip)
    {
        ArgumentNullException.ThrowIfNull(org);
        if (role == OrgRole.Owner || !org.RestrictStaffToPremises) return true;
        if (role == OrgRole.ItApprover && !org.RestrictApproversToPremises) return true;
        return Contains(org.AllowedNetworks, ip);
    }

    public const string BlockedMessage =
        "For your practice's security, staff can only sign in from the practice's own network. Connect to the office network and try again.";
}

/// <summary>
/// For /api/org and /api/admin: loads the user, checks they still exist, and enforces the premises network rule
/// on every request (not only at sign-in), so leaving the office ends access.
/// </summary>
public sealed class OrgUserMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AppDbContext db, SignInManager<ApplicationUser> signIn, Microsoft.Extensions.Options.IOptions<PlatformOptions> platform)
    {
        ArgumentNullException.ThrowIfNull(context);
        var path = context.Request.Path;
        if (!(path.StartsWithSegments("/api/org") || path.StartsWithSegments("/api/admin")) || context.User.Identity?.IsAuthenticated != true)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = userId is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Id == userId, context.RequestAborted).ConfigureAwait(false);
        var org = user is null ? null : await db.Organisations.FirstOrDefaultAsync(o => o.Id == user.OrganisationId, context.RequestAborted).ConfigureAwait(false);
        if (user is null || org is null)
        {
            await signIn.SignOutAsync().ConfigureAwait(false);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (!PremisesNetwork.IsAllowed(org, user.Role, context.Connection.RemoteIpAddress))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ApiError(PremisesNetwork.BlockedMessage), context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (org.IsDemo && !Demo.IsAllowedWrite(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ApiError(Demo.ReadOnlyMessage), context.RequestAborted).ConfigureAwait(false);
            return;
        }

        var admins = platform.Value.AdminEmails;
        context.Items[OrgUser.ItemKey] = new OrgUser
        {
            User = user,
            Organisation = org,
            IsPlatformAdmin = user.Email is not null && admins.Contains(user.Email, StringComparer.OrdinalIgnoreCase),
        };
        await next(context).ConfigureAwait(false);
    }
}

/// <summary>Endpoint filter: requires a minimum organisation role.</summary>
public sealed class RequireRole(OrgRole minimum) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        if (context.HttpContext.Items[OrgUser.ItemKey] is not OrgUser user)
        {
            return Results.Unauthorized();
        }

        if (user.Role < minimum)
        {
            return Results.Json(new ApiError("Your role does not allow this. Ask your practice owner."), statusCode: StatusCodes.Status403Forbidden);
        }

        return await next(context).ConfigureAwait(false);
    }
}

/// <summary>Endpoint filter: the provider's own staff only.</summary>
public sealed class RequirePlatformAdmin : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        return context.HttpContext.Items[OrgUser.ItemKey] is OrgUser { IsPlatformAdmin: true }
            ? await next(context).ConfigureAwait(false)
            : Results.Json(new ApiError("Provider staff only."), statusCode: StatusCodes.Status403Forbidden);
    }
}

/// <summary>Endpoint filter: cookie-authenticated changes must carry the anti-forgery header (CSRF protection).</summary>
public sealed class ValidateAntiforgery : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) && !HttpMethods.IsOptions(http.Request.Method))
        {
            var antiforgery = http.RequestServices.GetRequiredService<Microsoft.AspNetCore.Antiforgery.IAntiforgery>();
            if (!await antiforgery.IsRequestValidAsync(http).ConfigureAwait(false))
            {
                return Results.BadRequest(new ApiError("Your session security token is missing or expired. Refresh the page and try again."));
            }
        }

        return await next(context).ConfigureAwait(false);
    }
}
