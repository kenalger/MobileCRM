using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Activities;

public class CreateActivityRequest
{
    // Legacy free-text type (Call/Message/Meeting). Optional now — clients
    // may instead send ActivityTypeId. When only Type is sent, the server
    // resolves it to a matching org-scoped ActivityType.
    [MaxLength(20)]
    public string? Type { get; set; }

    // New maintainable activity type reference. Preferred for new clients.
    public int? ActivityTypeId { get; set; }

    // Optional. When omitted, the activity is logged with just a type
    // (and optionally images/location).
    [MaxLength(200)]
    public string? Subject { get; set; }

    [MaxLength(200)]
    public string? Location { get; set; }
}
