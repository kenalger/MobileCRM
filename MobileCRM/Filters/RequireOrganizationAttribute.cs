using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MobileCRM.Services;

namespace MobileCRM.Filters;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireOrganizationAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var currentUser = context.HttpContext.RequestServices
            .GetRequiredService<ICurrentUser>();
        await currentUser.LoadAsync(context.HttpContext.RequestAborted);

        // No local user means the JWT was valid but the Paylalo identity isn't
        // linked to a CRM Users row (or the user is disabled). From the CRM's
        // perspective, that request is not authenticated.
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

        if (currentUser.OrganizationId == 0)
        {
            context.Result = new ObjectResult(new
            {
                error = "OrganizationRequired",
                message = "You must create or join an organization before accessing CRM features."
            })
            {
                StatusCode = 403
            };
            return;
        }

        await next();
    }
}
