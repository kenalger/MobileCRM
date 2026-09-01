using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Connections;

/// <summary>
/// Allowed remote systems. Centralised so the service / controller / filters
/// share the same constants. Add new entries here when onboarding another
/// project to the connection bridge.
/// </summary>
public static class RemoteSystems
{
    public const string Pdms = "PDMS";
    /// <summary>Movere dispatch system (formerly "ACS"). Next.js app — its
    /// connection endpoints are Next API routes, not Supabase Edge Functions.</summary>
    public const string Movere = "MOVERE";
    /// <summary>General Trading ERP (Supabase project ptoxtnfbztlavbtkwjdb). Unlike
    /// PDMS/Movere this is NOT a pairing bridge — there is no handshake. The CRM
    /// holds the ERP's service_role key (encrypted) and talks to it over HTTPS /
    /// PostgREST: reads companies/branches/inventory and pushes a sales order via
    /// the crm_create_sales_order RPC. GENERAL orgs only. See
    /// Skills/generaltradingsalesorder.md.</summary>
    public const string GenTrade = "GENTRADE";

    public static bool IsKnown(string? value) =>
        string.Equals(value, Pdms, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, Movere, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, GenTrade, StringComparison.OrdinalIgnoreCase);

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (string.Equals(value, Pdms, StringComparison.OrdinalIgnoreCase)) return Pdms;
        if (string.Equals(value, Movere, StringComparison.OrdinalIgnoreCase)) return Movere;
        if (string.Equals(value, GenTrade, StringComparison.OrdinalIgnoreCase)) return GenTrade;
        return null;
    }
}

public static class ConnectionStatuses
{
    public const string PendingOutbound = "pending_outbound";
    public const string PendingInbound  = "pending_inbound";
    public const string Active          = "active";
    public const string Revoked         = "revoked";
    public const string Expired         = "expired";
}

public static class ConnectionDirections
{
    public const string Outbound = "outbound";
    public const string Inbound  = "inbound";
}

// ──────────────── request payloads ────────────────

public class CreateConnectionRequest
{
    /// <summary>
    /// Optional friendly label so admins can recognise the pairing. The
    /// remote's own org name is filled in automatically once confirm completes.
    /// </summary>
    [MaxLength(200)]
    public string? RemoteName { get; set; }
}

public class AcceptConnectionRequest
{
    /// <summary>
    /// Self-contained pairing token from the issuing system. Format:
    /// <c>mhi_&lt;base64url(JSON)&gt;</c>. The token embeds the remote system,
    /// org id, callback URL, verification secret, and expiry — so the user
    /// only has to paste this one value, not a URL + code pair.
    /// </summary>
    [Required]
    [MaxLength(2048)]
    public string ConnectionToken { get; set; } = string.Empty;

    /// <summary>
    /// Optional friendly label for the local row. The remote's own org name
    /// is also pulled from the token if present; this overrides it.
    /// </summary>
    [MaxLength(200)]
    public string? RemoteName { get; set; }
}

/// <summary>
/// Server-to-server payload: the accepting side posts this to the originating
/// side's confirm endpoint. Authenticated by the verification code only —
/// the key exchange is *what this endpoint sets up*, so we can't rely on a
/// connection key yet.
/// </summary>
public class ConfirmConnectionRequest
{
    [Required]
    [MaxLength(64)]
    public string VerificationCode { get; set; } = string.Empty;

    /// <summary>The remote system that accepted (the side calling us).</summary>
    [Required]
    [MaxLength(32)]
    public string RemoteSystem { get; set; } = RemoteSystems.Pdms;

    /// <summary>The accepting side's local org id (their identity from their side).</summary>
    [Required]
    [MaxLength(64)]
    public string RemoteOrgId { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? RemoteName { get; set; }

    [Required]
    [MaxLength(500)]
    [Url]
    public string RemoteFunctionsUrl { get; set; } = string.Empty;

    /// <summary>
    /// The API key the accepting side generated for THIS side to use when
    /// calling them. We store it (encrypted) as our outbound_key.
    /// </summary>
    [Required]
    [MaxLength(256)]
    public string OutboundKey { get; set; } = string.Empty;
}

public class ConfirmConnectionResponse
{
    public string LocalOrgId { get; set; } = string.Empty;
    public string LocalName  { get; set; } = string.Empty;

    /// <summary>
    /// The API key the originating side generated for the accepting side to
    /// use when calling them. The accepting side stores this as its outbound
    /// key, hashed copy only on this side.
    /// </summary>
    public string OutboundKey { get; set; } = string.Empty;

    public DateTime ActivatedAtUtc { get; set; }
}

public class RevokeConnectionRequest
{
    /// <summary>Optional reason for the activity log.</summary>
    [MaxLength(500)]
    public string? Reason { get; set; }
}

public class RotateKeysRequest
{
    /// <summary>
    /// Whether to rotate the inbound key (the secret WE issue to the remote)
    /// or the outbound key (which the remote re-issues to us). Defaults to
    /// inbound — that's the common case: the local admin suspects leak of
    /// the key the remote is holding.
    /// </summary>
    public string Side { get; set; } = "inbound"; // inbound | outbound
}

// ──────────────── responses ────────────────

public class ConnectionResponse
{
    public int Id { get; set; }
    public int OrganizationId { get; set; }
    public string RemoteSystem { get; set; } = string.Empty;
    public string? RemoteOrgId { get; set; }
    public string? RemoteName { get; set; }
    public string RemoteFunctionsUrl { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Direction { get; set; } = string.Empty;
    public string? InboundKeyLastFour { get; set; }
    public DateTime? VerificationCodeExpiresAtUtc { get; set; }
    public DateTime? ActivatedAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>
/// Returned ONCE from create / rotate (inbound side). The plaintext keys live
/// here exactly once — the caller is expected to display them and the user
/// is expected to copy them. The API can never show them again.
/// </summary>
public class ConnectionWithSecretResponse : ConnectionResponse
{
    /// <summary>
    /// Self-contained pairing token (`mhi_<base64url(JSON)>`). Returned by
    /// the create endpoint and meant to be copied verbatim to the remote
    /// admin. Carries the verification secret + everything the remote needs
    /// to call us back.
    /// </summary>
    public string? ConnectionToken { get; set; }

    /// <summary>
    /// Legacy field — the raw 12-char verification code. Kept for diagnostic
    /// display but the UI should prefer <see cref="ConnectionToken"/>.
    /// </summary>
    public string? VerificationCode { get; set; }

    public string? InboundKey { get; set; }
}

/// <summary>
/// Lightweight decoded view of a pasted token. The frontend calls
/// /api/connections/decode-token to render a confirmation preview before
/// the user commits to accepting.
/// </summary>
public class DecodedTokenResponse
{
    public string RemoteSystem { get; set; } = string.Empty;
    public string RemoteOrgId { get; set; } = string.Empty;
    public string? RemoteName { get; set; }
    public string RemoteFunctionsUrl { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
}

public class DecodeTokenRequest
{
    [Required]
    [MaxLength(2048)]
    public string ConnectionToken { get; set; } = string.Empty;
}

public class ConnectionEventResponse
{
    public long Id { get; set; }
    public string Direction { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public int? StatusCode { get; set; }
    public string? Message { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
