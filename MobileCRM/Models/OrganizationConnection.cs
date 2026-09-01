using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Cross-project organization pairing. One row represents the local CRM org's
/// connection to a remote organization on another system (currently only PDMS).
///
/// The two sides of a pairing each store their own row pointing at the other:
///   - The side that *initiated* the pairing keeps Direction="outbound".
///   - The side that *accepted* the verification code keeps Direction="inbound".
///
/// Once active, calls between the two systems are authenticated with rotated
/// API keys: the inbound key (which we generated and gave to the remote) is
/// stored hashed only, and the outbound key (which the remote generated for
/// us to use when calling them) is stored as ciphertext via DataProtection.
/// </summary>
public class OrganizationConnection
{
    public int Id { get; set; }

    /// <summary>The local CRM organization that owns this connection.</summary>
    public int OrganizationId { get; set; }
    public Organization? Organization { get; set; }

    /// <summary>Remote system name. "PDMS" today; future systems plug in here.</summary>
    [Required]
    [MaxLength(32)]
    public string RemoteSystem { get; set; } = "PDMS";

    /// <summary>
    /// Remote organization identifier as a string. PDMS orgs are UUIDs; future
    /// systems may use ints. Stored as text so the column doesn't have to
    /// change shape as new remote systems are added.
    /// </summary>
    [MaxLength(64)]
    public string? RemoteOrgId { get; set; }

    /// <summary>Display name of the remote org (snapshot at confirm time).</summary>
    [MaxLength(200)]
    public string? RemoteName { get; set; }

    /// <summary>
    /// Base URL used to call the remote system's endpoints. For PDMS this is
    /// `https://&lt;ref&gt;.supabase.co/functions/v1`. We append the specific
    /// function path at call time.
    /// </summary>
    [Required]
    [MaxLength(500)]
    public string RemoteFunctionsUrl { get; set; } = string.Empty;

    /// <summary>
    /// One of: pending_outbound, pending_inbound, active, revoked, expired.
    /// pending_outbound = we created and shared the code; waiting for remote to confirm.
    /// pending_inbound  = we accepted a code and called confirm; waiting for remote response (transient).
    /// active           = bidirectional keys exchanged and stored.
    /// revoked          = either side called revoke.
    /// expired          = verification code expired before confirm completed.
    /// </summary>
    [Required]
    [MaxLength(20)]
    public string Status { get; set; } = "pending_outbound";

    /// <summary>"outbound" (we initiated) or "inbound" (we accepted).</summary>
    [Required]
    [MaxLength(10)]
    public string Direction { get; set; } = "outbound";

    /// <summary>
    /// SHA-256 hex of the one-time verification code. The plaintext is shown
    /// to the creator exactly once at create time and never persisted.
    /// </summary>
    [MaxLength(128)]
    public string? VerificationCodeHash { get; set; }

    public DateTime? VerificationCodeExpiresAtUtc { get; set; }

    /// <summary>
    /// Encrypted outbound key. The plaintext is the API key the remote
    /// generated for us; we send it as `X-Connection-Key` when calling the
    /// remote. Encrypted via ASP.NET Core DataProtection (purpose
    /// "OrganizationConnection.OutboundKey").
    /// </summary>
    public string? OutboundKeyCiphertext { get; set; }

    /// <summary>
    /// SHA-256 hex of the inbound key — the key WE generated and gave to the
    /// remote. We never store the plaintext: every incoming request from the
    /// remote presents the key in `X-Connection-Key`, we hash it, and compare
    /// in constant time against this value.
    /// </summary>
    [MaxLength(128)]
    public string? InboundKeyHash { get; set; }

    /// <summary>Last 4 chars of the inbound key plaintext — display only.</summary>
    [MaxLength(8)]
    public string? InboundKeyLastFour { get; set; }

    /// <summary>
    /// Failed inbound-auth attempts since the last successful call. Combined
    /// with LockedUntilUtc to drive lockout.
    /// </summary>
    public int FailedAttempts { get; set; }

    public DateTime? LastFailedAttemptAtUtc { get; set; }

    /// <summary>Set when FailedAttempts crosses the threshold; cleared on success.</summary>
    public DateTime? LockedUntilUtc { get; set; }

    public DateTime? ActivatedAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }

    /// <summary>User id that created the local row.</summary>
    public int? CreatedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
