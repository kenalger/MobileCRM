using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Meta;

/// <summary>Rotate the token / app secret or rename the Page. Any field left
/// null is unchanged (the secrets are only re-encrypted when supplied).</summary>
public class UpdatePageConnectionRequest
{
    [MaxLength(200)]
    public string? PageName { get; set; }

    public string? PageAccessToken { get; set; }

    public string? AppSecret { get; set; }
}
