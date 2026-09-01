using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Activities;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/opportunities/{opportunityId:guid}/activities")]
[Authorize]
[RequireOrganization]
public class ActivitiesController : ControllerBase
{
    private readonly IActivityService _activityService;
    private readonly ICurrentUser _currentUser;

    public ActivitiesController(IActivityService activityService, ICurrentUser currentUser)
    {
        _activityService = activityService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<IActionResult> GetByOpportunityId(
        Guid opportunityId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] int? salesPersonId = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        var result = await _activityService.GetByOpportunityIdAsync(opportunityId, GetOrgId(), page, pageSize, salesPersonId);
        if (result == null) return NotFound();
        return Ok(result);
    }

    [HttpPost]
    public async Task<IActionResult> Create(Guid opportunityId, [FromBody] CreateActivityRequest request)
    {
        try
        {
            var activity = await _activityService.CreateAsync(opportunityId, request, GetUserId(), GetOrgId());
            return CreatedAtAction(nameof(GetByOpportunityId), new { opportunityId }, activity);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Multipart upload for one or more attachments on an existing activity.
    /// Field name: <c>files</c> (repeatable). Saves the blobs to Supabase
    /// Storage and returns the persisted attachment metadata.
    /// </summary>
    [HttpPost("{activityId:int}/attachments")]
    [RequestSizeLimit(25 * 1024 * 1024)] // 25 MB cap per request
    public async Task<IActionResult> UploadAttachments(
        Guid opportunityId,
        int activityId,
        [FromForm] List<IFormFile> files,
        CancellationToken cancellationToken)
    {
        if (files == null || files.Count == 0)
            return BadRequest(new { message = "No files provided." });

        var results = new List<DTOs.Activities.ActivityAttachmentResponse>();
        try
        {
            foreach (var file in files)
            {
                if (file.Length == 0) continue;
                await using var stream = file.OpenReadStream();
                var result = await _activityService.AttachFileAsync(
                    opportunityId,
                    activityId,
                    stream,
                    file.FileName,
                    file.ContentType ?? "application/octet-stream",
                    file.Length,
                    GetUserId(),
                    GetOrgId(),
                    cancellationToken);
                results.Add(result);
            }
            return Ok(results);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
