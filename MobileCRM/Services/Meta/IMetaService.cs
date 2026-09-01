using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Meta;

namespace MobileCRM.Services.Meta;

/// <summary>Org-facing operations: manage the Page connection and read the
/// mirrored conversations/messages. See Skills/meta.md §5.</summary>
public interface IMetaService
{
    Task<MetaPageConnectionResponse?> GetConnectionAsync(int orgId, string callbackUrl, CancellationToken ct);
    Task<MetaPageConnectionResponse> ConnectPageAsync(int orgId, int userId, ConnectPageRequest req, string callbackUrl, CancellationToken ct);
    Task<MetaPageConnectionResponse> UpdateConnectionAsync(int orgId, UpdatePageConnectionRequest req, string callbackUrl, CancellationToken ct);
    Task DisconnectAsync(int orgId, CancellationToken ct);

    /// <summary>Pulls the connected Page's Messenger conversations from the
    /// Graph API and mirrors inbound messages into the CRM (read-only). Used
    /// when the inbound webhook isn't delivering yet (pre-App-Review).</summary>
    Task<MetaSyncResultResponse> SyncConversationsAsync(int orgId, CancellationToken ct);

    Task<PagedResponse<MetaConversationResponse>> ListConversationsAsync(int orgId, int page, int pageSize, CancellationToken ct);
    Task<PagedResponse<MetaMessageResponse>> GetMessagesAsync(int orgId, Guid conversationId, int page, int pageSize, CancellationToken ct);
}
