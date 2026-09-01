using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MobileCRM.Services;

namespace MobileCRM.Filters;

/// <summary>
/// Tighter variant of <see cref="RequireAdminAttribute"/> for the cross-project
/// connection bridge: only Admin and CoAdmin can manage pairings. Supervisor
/// (which RequireAdmin treats as admin-equivalent for most internal CRM
/// resources) is intentionally excluded — a leaked / mis-rotated key on a
/// cross-project bridge has blast radius outside this CRM instance, so the
/// permission set is narrower than the in-app admin set.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireConnectionAdminAttribute : Attribute, IAsyncActionFilter
{
    private static readonly HashSet<string> AllowedRoles = new(StringComparer.Ordinal)
    {
        "Admin", "CoAdmin"
    };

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
                message = "Your account is not linked to this CRM."
            })
            { StatusCode = 401 };
            return;
        }

        if (!AllowedRoles.Contains(currentUser.Role))
        {
            context.Result = new ObjectResult(new
            {
                error = "ConnectionAdminRequired",
                message = "Only Admins and Co-Admins can manage organization connections."
            })
            { StatusCode = 403 };
            return;
        }

        await next();
    }
}
