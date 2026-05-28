namespace MobileCRM.DTOs.Organizations;

/// <summary>
/// Lightweight status payload used by the web/mobile shells to decide whether
/// to show the "Complete Organization Setup" modal on every app load. The
/// payload is intentionally minimal so the check is cheap and easy to poll.
/// </summary>
public class OrganizationSetupStatusResponse
{
    public int OrganizationId { get; set; }

    /// <summary>True once the organization has a non-null OrganizationType.</summary>
    public bool IsSetupComplete { get; set; }

    /// <summary>Current persisted value (or null if not yet set).</summary>
    public string? OrganizationType { get; set; }

    /// <summary>
    /// True when the calling user is allowed to set the value. Admin / CoAdmin
    /// / Supervisor can submit; everyone else sees a "waiting" message.
    /// </summary>
    public bool CanSetOrganizationType { get; set; }

    /// <summary>The calling user's role on the org — handy for the modal UI.</summary>
    public string Role { get; set; } = string.Empty;
}
