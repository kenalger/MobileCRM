namespace MobileCRM.DTOs.Organizations;

public class UserOrganizationResponse
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public int MemberCount { get; set; }

    /// <summary>"Trading" or "Realty" — controls per-opportunity item count.</summary>
    public string BusinessType { get; set; } = "Trading";

    /// <summary>
    /// "GENERAL" or "REALTY". Null until the admin completes the setup popup.
    /// Surfaced on the switcher payload so the panel can render at-a-glance
    /// type badges without an extra round trip per org.
    /// </summary>
    public string? OrganizationType { get; set; }
}
