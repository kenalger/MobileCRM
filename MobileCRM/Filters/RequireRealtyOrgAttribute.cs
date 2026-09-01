using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MobileCRM.Data;
using MobileCRM.DTOs.Organizations;
using MobileCRM.Services;

namespace MobileCRM.Filters;

/// <summary>
/// Gates an action (or controller) to organizations whose
/// <see cref="Models.Organization.OrganizationType"/> is REALTY. Used by the
/// realty-only modules: today reservations, in the future any other module that
/// only makes sense for property-focused tenants.
///
/// Layers on top of <c>[Authorize]</c> + <c>[RequireOrganization]</c> — those
/// guarantee a signed-in user with an active org; this one additionally checks
/// the org's module flag and 403s otherwise.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireRealtyOrgAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var currentUser = http.RequestServices.GetRequiredService<ICurrentUser>();
        await currentUser.LoadAsync(http.RequestAborted);

        if (!currentUser.IsAuthenticated || currentUser.OrganizationId == 0)
        {
            // Lean on RequireOrganizationAttribute for the authz error shape —
            // if this filter is hit standalone, just 403.
            context.Result = new ObjectResult(new
            {
                error = "OrganizationRequired",
                message = "You must be in an organization to use this feature."
            })
            { StatusCode = 403 };
            return;
        }

        var db = http.RequestServices.GetRequiredService<AppDbContext>();
        var org = await db.Organizations.FindAsync(new object[] { currentUser.OrganizationId }, http.RequestAborted);
        var orgType = OrganizationTypes.Normalize(org?.OrganizationType);

        if (orgType != OrganizationTypes.Realty)
        {
            context.Result = new ObjectResult(new
            {
                error = "RealtyOrgRequired",
                message = "This feature is only available for organizations configured as Realty."
            })
            { StatusCode = 403 };
            return;
        }

        await next();
    }
}
