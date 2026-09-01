using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class MetaRepository : IMetaRepository
{
    private readonly AppDbContext _db;
    public MetaRepository(AppDbContext db) { _db = db; }

    // Admin-tier roles excluded from the round-robin lead pool (Skills/meta.md
    // decision #6). Mirrors RequireAdminAttribute's elevated set.
    private static readonly string[] AdminRoles = { "Admin", "CoAdmin", "Supervisor" };

    // ── Page connection ──

    public Task<MetaPageConnection?> GetConnectionByOrgAsync(int orgId, CancellationToken ct) =>
        _db.MetaPageConnections.FirstOrDefaultAsync(c => c.OrganizationId == orgId, ct);

    public Task<MetaPageConnection?> GetConnectionByPageIdAsync(string pageId, CancellationToken ct) =>
        _db.MetaPageConnections.FirstOrDefaultAsync(c => c.PageId == pageId, ct);

    public Task<MetaPageConnection?> GetConnectionByVerifyTokenAsync(string verifyToken, CancellationToken ct) =>
        _db.MetaPageConnections.FirstOrDefaultAsync(c => c.WebhookVerifyToken == verifyToken, ct);

    public Task<List<MetaPageConnection>> GetActiveConnectionsAsync(CancellationToken ct) =>
        _db.MetaPageConnections.Where(c => c.Status == "active").ToListAsync(ct);

    public async Task AddConnectionAsync(MetaPageConnection connection, CancellationToken ct)
    {
        _db.MetaPageConnections.Add(connection);
        await Task.CompletedTask;
    }

    // ── Conversations / messages ──

    public Task<MetaConversation?> GetConversationByPsidAsync(int connectionId, string psid, CancellationToken ct) =>
        _db.MetaConversations.FirstOrDefaultAsync(
            c => c.MetaPageConnectionId == connectionId && c.SenderPsid == psid, ct);

    public async Task AddConversationAsync(MetaConversation conversation, CancellationToken ct)
    {
        _db.MetaConversations.Add(conversation);
        await Task.CompletedTask;
    }

    public async Task<(List<MetaConversation> Items, int TotalCount)> ListConversationsAsync(
        int orgId, int page, int pageSize, CancellationToken ct)
    {
        var query = _db.MetaConversations
            .Include(c => c.Person)
            .Where(c => c.OrganizationId == orgId)
            .OrderByDescending(c => c.LastMessageAtUtc);

        var total = await query.CountAsync(ct);
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        return (items, total);
    }

    public Task<MetaConversation?> GetConversationAsync(int orgId, Guid id, CancellationToken ct) =>
        _db.MetaConversations
            .Include(c => c.Person)
            .FirstOrDefaultAsync(c => c.OrganizationId == orgId && c.Id == id, ct);

    public Task<bool> MessageExistsByMidAsync(string mid, CancellationToken ct) =>
        _db.MetaMessages.AnyAsync(m => m.MetaMessageId == mid, ct);

    public async Task AddMessageAsync(MetaMessage message, CancellationToken ct)
    {
        _db.MetaMessages.Add(message);
        await Task.CompletedTask;
    }

    public Task<List<MetaMessage>> GetMessagesForConversationAsync(Guid conversationId, CancellationToken ct) =>
        _db.MetaMessages
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.SentAtUtc)
            .ToListAsync(ct);

    public async Task<(List<MetaMessage> Items, int TotalCount)> ListMessagesAsync(
        int orgId, Guid conversationId, int page, int pageSize, CancellationToken ct)
    {
        var query = _db.MetaMessages
            .Where(m => m.OrganizationId == orgId && m.ConversationId == conversationId)
            .OrderBy(m => m.SentAtUtc);

        var total = await query.CountAsync(ct);
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        return (items, total);
    }

    // ── Auto-convert pipeline helpers ──

    public Task<Person?> FindPersonForLeadAsync(
        int orgId, string? firstName, string? lastName, string? companyName,
        string? email, string? phone, CancellationToken ct)
    {
        var hasName = !string.IsNullOrWhiteSpace(firstName) && !string.IsNullOrWhiteSpace(lastName);
        var hasCompany = !string.IsNullOrWhiteSpace(companyName);
        var hasEmail = !string.IsNullOrWhiteSpace(email);
        var hasPhone = !string.IsNullOrWhiteSpace(phone);

        if (!hasName && !hasCompany && !hasEmail && !hasPhone)
            return Task.FromResult<Person?>(null);

        // Match on ANY supplied identifier (decision #7). Exact phone/email
        // matches are the strongest; name/company are best-effort.
        return _db.Persons
            .Where(p => p.OrganizationId == orgId && p.IsActive)
            .Where(p =>
                (hasPhone && p.Phone != null && p.Phone == phone) ||
                (hasEmail && p.Email != null && p.Email == email) ||
                (hasCompany && p.CompanyName != null && p.CompanyName == companyName) ||
                (hasName && p.FirstName == firstName && p.LastName == lastName))
            // Prefer the strongest match: phone, then email, then others.
            .OrderByDescending(p => hasPhone && p.Phone == phone)
            .ThenByDescending(p => hasEmail && p.Email == email)
            .FirstOrDefaultAsync(ct);
    }

    public Task<Person?> FindPersonByFacebookIdAsync(int orgId, string facebookId, CancellationToken ct) =>
        _db.Persons.FirstOrDefaultAsync(
            p => p.OrganizationId == orgId && p.IsActive && p.FacebookId == facebookId, ct);

    public Task<Person?> GetPersonByIdAsync(int orgId, Guid personId, CancellationToken ct) =>
        _db.Persons.FirstOrDefaultAsync(p => p.OrganizationId == orgId && p.Id == personId, ct);

    public async Task AddPersonAsync(Person person, CancellationToken ct)
    {
        _db.Persons.Add(person);
        await Task.CompletedTask;
    }

    public async Task<Source> GetOrCreateSourceAsync(int orgId, string name, CancellationToken ct)
    {
        var source = await _db.Sources
            .FirstOrDefaultAsync(s => s.OrganizationId == orgId && s.Name == name, ct);
        if (source != null) return source;

        source = new Source { OrganizationId = orgId, Name = name, IsActive = true };
        _db.Sources.Add(source);
        return source;
    }

    public Task<Opportunity?> GetOpenOpportunityForPersonAsync(int orgId, Guid personId, CancellationToken ct) =>
        _db.Opportunities
            .Where(o => o.OrganizationId == orgId
                && o.PersonId == personId
                && o.Status != "Won" && o.Status != "Lost")
            .OrderByDescending(o => o.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

    public async Task<int?> GetDefaultSalesStageIdAsync(int orgId, CancellationToken ct)
    {
        var stage = await _db.SalesStages
            .Where(s => s.OrganizationId == orgId && s.IsActive)
            .OrderBy(s => s.DisplayOrder)
            .FirstOrDefaultAsync(ct);
        return stage?.Id;
    }

    public async Task AddOpportunityAsync(Opportunity opportunity, CancellationToken ct)
    {
        _db.Opportunities.Add(opportunity);
        await Task.CompletedTask;
    }

    public Task<ActivityType?> GetMessageActivityTypeAsync(int orgId, CancellationToken ct) =>
        // Match on the stable Code slug, NOT the display Name. This org renamed
        // its "message" default to "Message/Call/Follow up" but the Code stays
        // "message" (Skills/meta.md §4 Step E).
        _db.ActivityTypes
            .Where(t => t.OrganizationId == orgId && t.IsActive && t.Code == "message")
            .OrderBy(t => t.SequenceNo)
            .FirstOrDefaultAsync(ct);

    public async Task AddActivityAsync(Activity activity, CancellationToken ct)
    {
        _db.Activities.Add(activity);
        await Task.CompletedTask;
    }

    public async Task<int?> PickRoundRobinMemberAsync(MetaPageConnection connection, CancellationToken ct)
    {
        // Active, non-admin members only, ordered stably by user id.
        var pool = await _db.OrganizationMembers
            .Where(m => m.OrganizationId == connection.OrganizationId
                && !AdminRoles.Contains(m.Role)
                && !m.User.IsDisabled)
            .OrderBy(m => m.UserId)
            .Select(m => m.UserId)
            .ToListAsync(ct);

        if (pool.Count == 0) return null;

        var cursor = connection.RrCursor;
        if (cursor < 0) cursor = 0;
        var idx = cursor % pool.Count;
        connection.RrCursor = cursor + 1;
        return pool[idx];
    }

    public Task<List<MetaSalesMember>> GetSalesMembersAsync(int orgId, CancellationToken ct) =>
        _db.OrganizationMembers
            .Where(m => m.OrganizationId == orgId
                && !AdminRoles.Contains(m.Role)
                && !m.User.IsDisabled)
            .OrderBy(m => m.UserId)
            .Select(m => new MetaSalesMember(m.UserId, m.User.FirstName, m.User.LastName))
            .ToListAsync(ct);

    public Task<Opportunity?> GetOpportunityByIdAsync(int orgId, Guid id, CancellationToken ct) =>
        _db.Opportunities.FirstOrDefaultAsync(o => o.OrganizationId == orgId && o.Id == id, ct);

    public async Task AddReassignmentHistoryAsync(ProspectReassignmentHistory history, CancellationToken ct)
    {
        await _db.ProspectReassignmentHistories.AddAsync(history, ct);
    }

    public async Task AddOpportunityHistoryAsync(OpportunityHistory history, CancellationToken ct)
    {
        await _db.OpportunityHistories.AddAsync(history, ct);
    }

    public Task SaveChangesAsync(CancellationToken ct) => _db.SaveChangesAsync(ct);
}
