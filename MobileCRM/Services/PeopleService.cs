using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Opportunities;
using MobileCRM.DTOs.People;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class PeopleService : IPeopleService
{
    private readonly IPersonRepository _personRepo;
    private readonly IOpportunityRepository _opportunityRepo;
    private readonly AppDbContext _context;

    public PeopleService(
        IPersonRepository personRepo,
        IOpportunityRepository opportunityRepo,
        AppDbContext context)
    {
        _personRepo = personRepo;
        _opportunityRepo = opportunityRepo;
        _context = context;
    }

    public async Task<PersonResponse?> GetByIdAsync(Guid id, int organizationId)
    {
        var person = await _personRepo.GetByIdAsync(id, organizationId);
        return person == null ? null : MapToResponse(person);
    }

    public async Task<PagedResponse<PersonResponse>> GetPagedAsync(
        int organizationId, int page, int pageSize,
        string? search = null,
        string? status = null, int? sourceId = null,
        int? ownerUserId = null,
        bool includeUnowned = false,
        bool unownedOnly = false)
    {
        var (items, totalCount) = await _personRepo.GetPagedAsync(
            organizationId, page, pageSize, search, status, sourceId, ownerUserId, includeUnowned, unownedOnly);

        return new PagedResponse<PersonResponse>
        {
            Items = items.Select(MapToResponse).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<PersonResponse> CreateAsync(CreatePersonRequest request, int ownerUserId, int organizationId)
    {
        var person = new Person
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            OwnerUserId = ownerUserId,
            Status = request.Status ?? "Contacted",
            FirstName = request.FirstName,
            LastName = request.LastName,
            Email = request.Email,
            Phone = request.Phone,
            CompanyName = request.CompanyName,
            SourceId = request.SourceId,
            Notes = request.Notes,
        };

        await _personRepo.CreateAsync(person);

        // Re-fetch to load Source navigation
        var saved = await _personRepo.GetByIdAsync(person.Id, organizationId);
        return MapToResponse(saved!);
    }

    public async Task<PersonResponse?> UpdateAsync(Guid id, UpdatePersonRequest request, int organizationId)
    {
        var person = await _personRepo.GetByIdAsync(id, organizationId);
        if (person == null) return null;

        person.FirstName = request.FirstName;
        person.LastName = request.LastName;
        person.Email = request.Email;
        person.Phone = request.Phone;
        person.CompanyName = request.CompanyName;
        person.SourceId = request.SourceId;
        person.Notes = request.Notes;
        person.IsActive = request.IsActive;

        if (!string.IsNullOrEmpty(request.Status))
            person.Status = request.Status;

        await _personRepo.UpdateAsync(person);

        // Re-fetch to load Source navigation
        var saved = await _personRepo.GetByIdAsync(person.Id, organizationId);
        return MapToResponse(saved!);
    }

    public async Task<PersonResponse?> ChangeStatusAsync(Guid id, string status, int organizationId)
    {
        var person = await _personRepo.GetByIdAsync(id, organizationId);
        if (person == null) return null;

        person.Status = status;
        person.UpdatedAtUtc = DateTime.UtcNow;
        await _personRepo.UpdateAsync(person);

        var saved = await _personRepo.GetByIdAsync(person.Id, organizationId);
        return MapToResponse(saved!);
    }

    public async Task<PersonResponse?> ReassignAsync(Guid id, int? newOwnerUserId, int organizationId)
    {
        var person = await _personRepo.GetByIdAsync(id, organizationId);
        if (person == null) return null;

        // null = release the contact (make it unowned). Anyone can then claim
        // it via a reassign-to-self call.
        if (newOwnerUserId.HasValue)
        {
            var isMember = await _context.OrganizationMembers
                .AnyAsync(m => m.OrganizationId == organizationId
                    && m.UserId == newOwnerUserId.Value
                    && !m.User.IsDisabled);
            if (!isMember)
                throw new InvalidOperationException("Target user is not an active member of this organization.");
        }

        person.OwnerUserId = newOwnerUserId;
        person.UpdatedAtUtc = DateTime.UtcNow;
        await _personRepo.UpdateAsync(person);

        var saved = await _personRepo.GetByIdAsync(person.Id, organizationId);
        return MapToResponse(saved!);
    }

    internal static PersonResponse MapToResponse(Person person)
    {
        return new PersonResponse
        {
            Id = person.Id,
            OrganizationId = person.OrganizationId,
            OwnerUserId = person.OwnerUserId,
            OwnerName = person.OwnerUser == null
                ? null
                : $"{person.OwnerUser.FirstName} {person.OwnerUser.LastName}".Trim(),
            Status = person.Status,
            FirstName = person.FirstName,
            LastName = person.LastName,
            Email = person.Email ?? string.Empty,
            Phone = person.Phone,
            CompanyName = person.CompanyName,
            SourceId = person.SourceId,
            SourceName = person.Source?.Name,
            Notes = person.Notes,
            IsActive = person.IsActive,
            CreatedAtUtc = person.CreatedAtUtc,
            UpdatedAtUtc = person.UpdatedAtUtc,
        };
    }
}
