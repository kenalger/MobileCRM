using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MobileCRM.Services;

namespace MobileCRM.Filters;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireAdminAttribute : Attribute, IAsyncActionFilter
{
    // Admin-tier roles that share the elevated permission set. Supervisor is
    // treated like CoAdmin for permissions but is excluded from reports/KPI
    // elsewhere — that exclusion lives in the report services, not here.
    private static readonly HashSet<string> AdminRoles = new(StringComparer.Ordinal)
    {
        "Admin", "CoAdmin", "Supervisor"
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
                message = "Your account is not linked to this CRM. Contact your administrator."
            })
            {
                StatusCode = 401
            };
            return;
        }

        if (!AdminRoles.Contains(currentUser.Role))
        {
            context.Result = new ObjectResult(new
            {
                error = "AdminRequired",
                message = "Only organization admins, co-admins, and supervisors can access this resource."
            })
            {
                StatusCode = 403
            };
            return;
        }

        await next();
    }
}
