using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Services;

namespace MobileCRM.Filters;

/// <summary>
/// Gates the platform-wide Super Admin surface.
///
/// Deliberately reads <c>Users.IsSuperAdmin</c> from the database rather than
/// trusting a JWT claim. Two reasons:
///
/// 1. There are two token issuers (see <see cref="CurrentUser"/>). Legacy CRM
///    tokens carry CRM claims; Paylalo Supabase tokens carry only sub + email.
///    A claim-based gate would be invisible to every Paylalo-issued token.
/// 2. Tokens live for 7 days (JwtSettings:ExpiryMinutes). A claim would keep
///    granting access for a week after the flag is revoked.
///
/// One extra query, only on super-admin routes. Revocation takes effect on the
/// very next request.
///
/// Note this filter does NOT imply <see cref="RequireOrganizationAttribute"/> —
/// a super admin is platform-wide and may belong to no organization at all.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireSuperAdminAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var currentUser = context.HttpContext.RequestServices
            .GetRequiredService<ICurrentUser>();
        await currentUser.LoadAsync(context.HttpContext.RequestAborted);

        if (!currentUser.IsAuthenticated)
        {
            context.Result = new ObjectResult(new
            {
                error = "Unauthenticated",
                code = "unauthenticated",
                message = "Your account is not linked to this CRM. Contact your administrator."
            })
            {
                StatusCode = 401
            };
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var isSuperAdmin = await db.Users
            .Where(u => u.Id == currentUser.UserId)
            .Select(u => u.IsSuperAdmin)
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        if (!isSuperAdmin)
        {
            context.Result = new ObjectResult(new
            {
                error = "SuperAdminRequired",
                code = "not_super_admin",
                message = "This account does not have Super Admin access."
            })
            {
                StatusCode = 403
            };
            return;
        }

        await next();
    }
}
