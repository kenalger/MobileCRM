namespace MobileCRM.Services;

// Resolves the local CRM User row from the JWT issued by Paylalo Supabase Auth.
// Scoped lifetime: one instance per request, memoizes the DB lookup so multiple
// filters + the controller don't re-query. See AUTH_HANDOFF.md.
public interface ICurrentUser
{
    // Local DB user ID (int). 0 if no authenticated user resolved.
    int UserId { get; }

    // The Paylalo auth sub (UUID). Empty Guid if unauthenticated.
    Guid AuthSub { get; }

    // Email from the JWT. Used for first-time linking.
    string Email { get; }

    // Active OrganizationId for this user. 0 if user has no membership.
    int OrganizationId { get; }

    // CRM role within the active org ("Admin", "CoAdmin", "Supervisor",
    // "Member"). "Member" is the default when no membership is found.
    string Role { get; }

    // True once LoadAsync has populated the values for this request.
    bool IsLoaded { get; }

    // True if the JWT was valid AND a local User row was found/linked.
    // False means the request should be treated as unauthenticated by the
    // CRM authorization layer (filters return 401).
    bool IsAuthenticated { get; }

    // Idempotent — call from filters before reading any of the properties.
    Task LoadAsync(CancellationToken ct = default);
}
