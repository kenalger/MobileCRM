using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Meta;

/// <summary>Admin connects a Facebook Page to their org. Secrets are encrypted
/// at rest; never echoed back. See Skills/meta.md §5.</summary>
public class ConnectPageRequest
{
    [Required, MaxLength(64)]
    public string PageId { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string PageName { get; set; } = string.Empty;

    [Required]
    public string PageAccessToken { get; set; } = string.Empty;

    [Required]
    public string AppSecret { get; set; } = string.Empty;
}
