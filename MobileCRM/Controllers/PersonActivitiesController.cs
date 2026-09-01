using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Activities;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

/// <summary>
/// Activities logged against a contact. A contact does not need a deal to have
/// activity — rows created here carry a NULL DealId and are credited to the
/// rep's activity KPI immediately. When a deal is later created for the
/// contact, these activities surface on that deal's timeline automatically
/// (read-time union — nothing is moved or copied).
/// </summary>
[ApiController]
[Route("api/people/{personId:guid}/activities")]
[Authorize]
[RequireOrganization]
public class PersonActivitiesController : ControllerBase
{
    private readonly IActivityService _activityService;
    private readonly ICurrentUser _currentUser;

    public PersonActivitiesController(IActivityService activityService, ICurrentUser currentUser)
    {
        _activityService = activityService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// The contact's full timeline: pre-deal activities plus everything logged
    /// against any of its deals.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetByPersonId(
        Guid personId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] int? salesPersonId = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        var result = await _activityService.GetByPersonIdAsync(personId, GetOrgId(), page, pageSize, salesPersonId);
        if (result == null) return NotFound();
        return Ok(result);
    }

    [HttpPost]
    public async Task<IActionResult> Create(Guid personId, [FromBody] CreateActivityRequest request)
    {
        try
        {
            var activity = await _activityService.CreateForPersonAsync(personId, request, GetUserId(), GetOrgId());
            return CreatedAtAction(nameof(GetByPersonId), new { personId }, activity);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Multipart upload for attachments on a contact activity. Mirrors the
    /// deal-scoped route — clients may save an activity with just a type and
    /// an image.
    /// </summary>
    [HttpPost("{activityId:int}/attachments")]
    [RequestSizeLimit(25 * 1024 * 1024)] // 25 MB cap per request
    public async Task<IActionResult> UploadAttachments(
        Guid personId,
        int activityId,
        [FromForm] List<IFormFile> files,
        CancellationToken cancellationToken)
    {
        if (files == null || files.Count == 0)
            return BadRequest(new { message = "No files provided." });

        var results = new List<ActivityAttachmentResponse>();
        try
        {
            foreach (var file in files)
            {
                if (file.Length == 0) continue;
                await using var stream = file.OpenReadStream();
                var result = await _activityService.AttachFileToActivityAsync(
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
