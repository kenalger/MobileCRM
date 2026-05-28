using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// One file attached to an Activity. We never store binary in Postgres — the
/// file lives in Supabase Storage and we only persist its public URL plus a
/// little metadata for display.
/// </summary>
public class ActivityAttachment
{
    public int Id { get; set; }

    public int ActivityId { get; set; }

    /// <summary>Display name (original filename when uploaded).</summary>
    [Required, MaxLength(255)]
    public string FileName { get; set; } = string.Empty;

    /// <summary>Publicly resolvable URL into Supabase Storage.</summary>
    [Required, MaxLength(1000)]
    public string FileUrl { get; set; } = string.Empty;

    /// <summary>MIME type (e.g. image/jpeg). Nullable for forward-compat.</summary>
    [MaxLength(100)]
    public string? FileType { get; set; }

    /// <summary>Size in bytes. 0 when unknown.</summary>
    public long FileSize { get; set; }

    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    public int UploadedBy { get; set; }

    // Navigation
    public Activity Activity { get; set; } = null!;
}
