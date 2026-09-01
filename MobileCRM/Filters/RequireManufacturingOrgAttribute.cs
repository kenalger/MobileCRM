using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MobileCRM.Data;
using MobileCRM.DTOs.Organizations;
using MobileCRM.Services;

namespace MobileCRM.Filters;

/// <summary>
/// Gates an action (or controller) to organizations whose
/// <see cref="Models.Organization.OrganizationType"/> is MANUFACTURING. Used by
/// the manufacturing-only Convert-to-Dispatch flow (push a Won deal to Movere).
///
/// Sibling of <see cref="RequireRealtyOrgAttribute"/> (which gates REALTY for
/// PDMS reservations) — same axis, different value. Layers on top of
/// <c>[Authorize]</c> + <c>[RequireOrganization]</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireManufacturingOrgAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var currentUser = http.RequestServices.GetRequiredService<ICurrentUser>();
        await currentUser.LoadAsync(http.RequestAborted);

        if (!currentUser.IsAuthenticated || currentUser.OrganizationId == 0)
        {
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

        if (orgType != OrganizationTypes.Manufacturing)
        {
            context.Result = new ObjectResult(new
            {
                error = "ManufacturingOrgRequired",
                message = "This feature is only available for organizations configured as Manufacturing."
            })
            { StatusCode = 403 };
            return;
        }

        await next();
    }
}
