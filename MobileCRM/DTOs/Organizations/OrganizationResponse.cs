namespace MobileCRM.DTOs.Organizations;

public class OrganizationResponse
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string InviteCode { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string BusinessType { get; set; } = "Trading";
    /// <summary>
    /// "GENERAL" or "REALTY". Nullable for legacy production orgs that have
    /// not yet completed the setup popup. The web/mobile shells trigger the
    /// setup modal whenever this value is null.
    /// </summary>
    public string? OrganizationType { get; set; }
    public int MemberCount { get; set; }
    public DateTime CreatedAt { get; set; }
}
