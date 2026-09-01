namespace MobileCRM.DTOs.Organizations;

public class UserOrganizationResponse
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public int MemberCount { get; set; }

    /// <summary>
    /// "GENERAL", "REALTY", or "MANUFACTURING". Null until the admin completes
    /// the setup popup. Surfaced on the switcher payload so the panel can render
    /// at-a-glance type badges without an extra round trip per org.
    /// </summary>
    public string? OrganizationType { get; set; }
}
