namespace MobileCRM.DTOs.Opportunities;

/// <summary>
/// Result of pushing a Won deal to Movere via Convert-to-Dispatch. Mirrors the
/// PDMS <c>PushReservationResponse</c> shape.
/// </summary>
public class ConvertToDispatchResponse
{
    /// <summary>True when the push reached Movere (or a cached id was returned).</summary>
    public bool Ok { get; set; }
    /// <summary>Movere-side dispatch id (uuid). Populated for both fresh and cached pushes.</summary>
    public Guid? RemoteDispatchId { get; set; }
    public DateTime? ConvertedAtUtc { get; set; }
    /// <summary>True when the push was a no-op because the deal was already
    /// dispatched (ConvertedToDispatchAtUtc was set and force=false).</summary>
    public bool AlreadyConverted { get; set; }
}
