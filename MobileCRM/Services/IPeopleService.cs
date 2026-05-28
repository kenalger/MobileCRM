using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.People;

namespace MobileCRM.Services;

public interface IPeopleService
{
    Task<PersonResponse?> GetByIdAsync(Guid id, int organizationId);
    Task<PagedResponse<PersonResponse>> GetPagedAsync(
        int organizationId, int page, int pageSize,
        string? search = null,
        string? status = null, int? sourceId = null,
        int? ownerUserId = null,
        bool includeUnowned = false,
        bool unownedOnly = false);
    Task<PersonResponse> CreateAsync(CreatePersonRequest request, int ownerUserId, int organizationId);
    Task<PersonResponse?> UpdateAsync(Guid id, UpdatePersonRequest request, int organizationId);
    Task<PersonResponse?> ChangeStatusAsync(Guid id, string status, int organizationId);
    /// <summary>
    /// Reassign a contact. Pass <paramref name="newOwnerUserId"/> = null to
    /// release the contact (make it unowned and claimable by anyone in the
    /// organization). Throws InvalidOperationException if the target user is
    /// not an active member of the same organization.
    /// </summary>
    Task<PersonResponse?> ReassignAsync(Guid id, int? newOwnerUserId, int organizationId);
}
