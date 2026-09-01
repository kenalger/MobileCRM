using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Meta;
using MobileCRM.Models;
using MobileCRM.Repositories;
using MobileCRM.Services.Connections;

namespace MobileCRM.Services.Meta;

public class MetaService : IMetaService
{
    private readonly IMetaRepository _repo;
    private readonly IConnectionCrypto _crypto;
    private readonly IMetaGraphReader _graphReader;

    public MetaService(IMetaRepository repo, IConnectionCrypto crypto, IMetaGraphReader graphReader)
    {
        _repo = repo;
        _crypto = crypto;
        _graphReader = graphReader;
    }

    public async Task<MetaPageConnectionResponse?> GetConnectionAsync(int orgId, string callbackUrl, CancellationToken ct)
    {
        var c = await _repo.GetConnectionByOrgAsync(orgId, ct);
        return c == null ? null : Map(c, callbackUrl);
    }

    public async Task<MetaPageConnectionResponse> ConnectPageAsync(
        int orgId, int userId, ConnectPageRequest req, string callbackUrl, CancellationToken ct)
    {
        // One active Page per org.
        var existing = await _repo.GetConnectionByOrgAsync(orgId, ct);
        if (existing != null && existing.Status == "active")
            throw new InvalidOperationException("A Facebook Page is already connected to this organization. Update or disconnect it first.");

        // A given Page can belong to only one org.
        var byPage = await _repo.GetConnectionByPageIdAsync(req.PageId, ct);
        if (byPage != null && byPage.OrganizationId != orgId)
            throw new InvalidOperationException("This Facebook Page is already connected to another organization.");

        var tokenCipher = _crypto.Protect(req.PageAccessToken);
        var secretCipher = _crypto.Protect(req.AppSecret);
        var verifyToken = _crypto.GenerateApiKey();

        MetaPageConnection conn;
        if (existing != null)
        {
            // Reactivate a previously-revoked connection in place (keeps the
            // thread history that cascades off this row).
            existing.PageId = req.PageId;
            existing.PageName = req.PageName;
            existing.PageAccessTokenCiphertext = tokenCipher;
            existing.AppSecretCiphertext = secretCipher;
            existing.WebhookVerifyToken = verifyToken;
            existing.CreatedByUserId = userId;
            existing.Status = "active";
            // Reconnecting starts the lead clock fresh — only chats from now on
            // auto-convert; the thread history that cascades off this row stays.
            existing.LeadCutoffUtc = DateTime.UtcNow;
            existing.UpdatedAtUtc = DateTime.UtcNow;
            conn = existing;
        }
        else
        {
            conn = new MetaPageConnection
            {
                OrganizationId = orgId,
                CreatedByUserId = userId,
                PageId = req.PageId,
                PageName = req.PageName,
                PageAccessTokenCiphertext = tokenCipher,
                AppSecretCiphertext = secretCipher,
                WebhookVerifyToken = verifyToken,
                Status = "active",
                // Only chats from the connect moment onward auto-convert.
                LeadCutoffUtc = DateTime.UtcNow,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
            };
            await _repo.AddConnectionAsync(conn, ct);
        }

        await _repo.SaveChangesAsync(ct);
        return Map(conn, callbackUrl, req.PageAccessToken);
    }

    public async Task<MetaPageConnectionResponse> UpdateConnectionAsync(
        int orgId, UpdatePageConnectionRequest req, string callbackUrl, CancellationToken ct)
    {
        var conn = await _repo.GetConnectionByOrgAsync(orgId, ct)
            ?? throw new KeyNotFoundException("No Facebook Page is connected to this organization.");

        if (!string.IsNullOrWhiteSpace(req.PageName)) conn.PageName = req.PageName!;
        if (!string.IsNullOrWhiteSpace(req.PageAccessToken))
            conn.PageAccessTokenCiphertext = _crypto.Protect(req.PageAccessToken!);
        if (!string.IsNullOrWhiteSpace(req.AppSecret))
            conn.AppSecretCiphertext = _crypto.Protect(req.AppSecret!);

        // Re-pasting credentials recovers from an error state.
        conn.Status = "active";
        conn.UpdatedAtUtc = DateTime.UtcNow;
        await _repo.SaveChangesAsync(ct);

        return Map(conn, callbackUrl, string.IsNullOrWhiteSpace(req.PageAccessToken) ? null : req.PageAccessToken);
    }

    public async Task DisconnectAsync(int orgId, CancellationToken ct)
    {
        var conn = await _repo.GetConnectionByOrgAsync(orgId, ct)
            ?? throw new KeyNotFoundException("No Facebook Page is connected to this organization.");
        conn.Status = "revoked";
        conn.UpdatedAtUtc = DateTime.UtcNow;
        await _repo.SaveChangesAsync(ct);
    }

    public async Task<MetaSyncResultResponse> SyncConversationsAsync(int orgId, CancellationToken ct)
    {
        var conn = await _repo.GetConnectionByOrgAsync(orgId, ct)
            ?? throw new KeyNotFoundException("No Facebook Page is connected to this organization.");
        if (conn.Status != "active")
            throw new InvalidOperationException("The Facebook Page connection is not active. Re-paste the credentials first.");

        string token;
        try { token = _crypto.Unprotect(conn.PageAccessTokenCiphertext); }
        catch { throw new InvalidOperationException("Stored Page token could not be decrypted. Re-paste it via Update credentials."); }

        var result = await _graphReader.SyncConnectionAsync(conn, token, ct);

        // The pipeline stamps LastSyncAtUtc on each ingest; stamp here too so a
        // zero-new-message pass still records that the sync ran.
        conn.LastSyncAtUtc = DateTime.UtcNow;
        await _repo.SaveChangesAsync(ct);

        return new MetaSyncResultResponse
        {
            ConversationsScanned = result.ConversationsScanned,
            MessagesIngested = result.MessagesIngested,
            SyncedAtUtc = conn.LastSyncAtUtc.Value,
        };
    }

    public async Task<PagedResponse<MetaConversationResponse>> ListConversationsAsync(
        int orgId, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Clamp(page, pageSize);
        var (items, total) = await _repo.ListConversationsAsync(orgId, page, pageSize, ct);
        return new PagedResponse<MetaConversationResponse>
        {
            Items = items.Select(MapConversation).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = total,
        };
    }

    public async Task<PagedResponse<MetaMessageResponse>> GetMessagesAsync(
        int orgId, Guid conversationId, int page, int pageSize, CancellationToken ct)
    {
        var conv = await _repo.GetConversationAsync(orgId, conversationId, ct)
            ?? throw new KeyNotFoundException("Conversation not found.");

        (page, pageSize) = Clamp(page, pageSize);
        var (items, total) = await _repo.ListMessagesAsync(orgId, conv.Id, page, pageSize, ct);
        return new PagedResponse<MetaMessageResponse>
        {
            Items = items.Select(m => new MetaMessageResponse
            {
                Id = m.Id,
                Direction = m.Direction,
                Text = m.Text,
                AttachmentsJson = m.AttachmentsJson,
                SentAtUtc = m.SentAtUtc,
            }).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = total,
        };
    }

    // ── mapping ──

    private MetaPageConnectionResponse Map(MetaPageConnection c, string callbackUrl, string? knownPlaintextToken = null)
    {
        var tail = knownPlaintextToken != null
            ? _crypto.LastFour(knownPlaintextToken)
            : TryTokenTail(c.PageAccessTokenCiphertext);

        return new MetaPageConnectionResponse
        {
            Id = c.Id,
            PageId = c.PageId,
            PageName = c.PageName,
            Status = c.Status,
            TokenTail = tail,
            WebhookVerifyToken = c.WebhookVerifyToken,
            WebhookCallbackUrl = callbackUrl,
            LastSyncAtUtc = c.LastSyncAtUtc,
            CreatedAtUtc = c.CreatedAtUtc,
        };
    }

    private string TryTokenTail(string ciphertext)
    {
        try { return _crypto.LastFour(_crypto.Unprotect(ciphertext)); }
        catch { return "????"; }
    }

    private static MetaConversationResponse MapConversation(MetaConversation c) => new()
    {
        Id = c.Id,
        SenderPsid = c.SenderPsid,
        SenderName = c.SenderName,
        PersonId = c.PersonId,
        PersonName = c.Person == null ? null : $"{c.Person.FirstName} {c.Person.LastName}".Trim(),
        OpportunityId = c.OpportunityId,
        LastMessagePreview = c.LastMessagePreview,
        LastMessageAtUtc = c.LastMessageAtUtc,
        UnreadCount = c.UnreadCount,
        CreatedAtUtc = c.CreatedAtUtc,
    };

    private static (int page, int pageSize) Clamp(int page, int pageSize)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 100) pageSize = 100;
        return (page, pageSize);
    }
}
