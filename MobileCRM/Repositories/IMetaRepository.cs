using MobileCRM.Models;

namespace MobileCRM.Repositories;

/// <summary>An active, non-admin sales member eligible to own Messenger leads.</summary>
public record MetaSalesMember(int UserId, string FirstName, string LastName);

/// <summary>
/// Data access for the Meta (Facebook Page) integration: the per-org Page
/// connection, the mirrored conversations/messages, and the lookups the
/// auto-convert pipeline needs (contact dedupe, deal resolution, message
/// activity type, round-robin pool). See Skills/meta.md.
/// </summary>
public interface IMetaRepository
{
    // ── Page connection ──
    Task<MetaPageConnection?> GetConnectionByOrgAsync(int orgId, CancellationToken ct);
    Task<MetaPageConnection?> GetConnectionByPageIdAsync(string pageId, CancellationToken ct);
    Task<MetaPageConnection?> GetConnectionByVerifyTokenAsync(string verifyToken, CancellationToken ct);
    Task<List<MetaPageConnection>> GetActiveConnectionsAsync(CancellationToken ct);
    Task AddConnectionAsync(MetaPageConnection connection, CancellationToken ct);

    // ── Conversations / messages ──
    Task<MetaConversation?> GetConversationByPsidAsync(int connectionId, string psid, CancellationToken ct);
    Task AddConversationAsync(MetaConversation conversation, CancellationToken ct);
    Task<(List<MetaConversation> Items, int TotalCount)> ListConversationsAsync(int orgId, int page, int pageSize, CancellationToken ct);
    Task<MetaConversation?> GetConversationAsync(int orgId, Guid id, CancellationToken ct);
    Task<bool> MessageExistsByMidAsync(string mid, CancellationToken ct);
    Task AddMessageAsync(MetaMessage message, CancellationToken ct);
    Task<(List<MetaMessage> Items, int TotalCount)> ListMessagesAsync(int orgId, Guid conversationId, int page, int pageSize, CancellationToken ct);
    /// <summary>All persisted messages for a thread, oldest first. Used to backfill
    /// the whole conversation as deal activities when a lead first qualifies.</summary>
    Task<List<MetaMessage>> GetMessagesForConversationAsync(Guid conversationId, CancellationToken ct);

    // ── Auto-convert pipeline helpers ──
    Task<Person?> FindPersonForLeadAsync(int orgId, string? firstName, string? lastName, string? companyName, string? email, string? phone, CancellationToken ct);
    /// <summary>Finds an existing contact by Facebook PSID (returning-customer dedupe).</summary>
    Task<Person?> FindPersonByFacebookIdAsync(int orgId, string facebookId, CancellationToken ct);
    Task<Person?> GetPersonByIdAsync(int orgId, Guid personId, CancellationToken ct);
    Task AddPersonAsync(Person person, CancellationToken ct);
    Task<Source> GetOrCreateSourceAsync(int orgId, string name, CancellationToken ct);
    Task<Opportunity?> GetOpenOpportunityForPersonAsync(int orgId, Guid personId, CancellationToken ct);
    Task<int?> GetDefaultSalesStageIdAsync(int orgId, CancellationToken ct);
    Task AddOpportunityAsync(Opportunity opportunity, CancellationToken ct);
    Task<ActivityType?> GetMessageActivityTypeAsync(int orgId, CancellationToken ct);
    Task AddActivityAsync(Activity activity, CancellationToken ct);

    /// <summary>Picks the next non-admin, active member for round-robin lead
    /// assignment and advances the connection's cursor (in-memory; persisted on
    /// the next SaveChanges). Returns null when the pool is empty.</summary>
    Task<int?> PickRoundRobinMemberAsync(MetaPageConnection connection, CancellationToken ct);

    /// <summary>All active, non-admin sales members (the same pool round-robin
    /// draws from) with their names — used to match a rep's "This is Earl"
    /// self-introduction to a CRM user.</summary>
    Task<List<MetaSalesMember>> GetSalesMembersAsync(int orgId, CancellationToken ct);

    /// <summary>The deal by id within an org (for reassigning a lead to the rep
    /// who introduced themselves). Null if not found.</summary>
    Task<Opportunity?> GetOpportunityByIdAsync(int orgId, Guid id, CancellationToken ct);

    /// <summary>Appends a deal reassignment-history row (the "Movement of Sales
    /// Representative" audit). Persisted on the next SaveChanges.</summary>
    Task AddReassignmentHistoryAsync(ProspectReassignmentHistory history, CancellationToken ct);

    /// <summary>Appends an Opportunity history row. Persisted on the next SaveChanges.</summary>
    Task AddOpportunityHistoryAsync(OpportunityHistory history, CancellationToken ct);

    Task SaveChangesAsync(CancellationToken ct);
}
