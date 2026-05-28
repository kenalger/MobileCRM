namespace MobileCRM.DTOs.Terms;

public class TermsResponse
{
    public string Version { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public DateTime LastUpdatedUtc { get; set; }
}

public class TermsStatusResponse
{
    public string CurrentVersion { get; set; } = string.Empty;
    public bool HasAcceptedCurrent { get; set; }
    public string? AcceptedVersion { get; set; }
    public DateTime? AcceptedDateUtc { get; set; }
}

public class AcceptTermsRequest
{
    public string Version { get; set; } = string.Empty;
}

public class AcceptTermsResponse
{
    public string AcceptedVersion { get; set; } = string.Empty;
    public DateTime AcceptedDateUtc { get; set; }
}
