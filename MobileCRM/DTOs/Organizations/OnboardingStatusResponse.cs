namespace MobileCRM.DTOs.Organizations;

public class OnboardingStatusResponse
{
    public bool HasOrganization { get; set; }
    public OrganizationResponse? Organization { get; set; }
}
