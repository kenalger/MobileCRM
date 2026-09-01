namespace MobileCRM.DTOs.Activities;

public class ActivityResponse
{
    public int Id { get; set; }
    public int SalesPersonId { get; set; }
    public string Type { get; set; } = string.Empty;
    public int? ActivityTypeId { get; set; }
    public string? ActivityTypeName { get; set; }
    public string? ActivityTypeCategory { get; set; }
    public string? Subject { get; set; }
    public DateTime Timestamp { get; set; }

    // Nullable since 2026-08-12: an activity logged against a contact that has
    // no deal yet has no opportunity. Clients that assumed a non-null uuid here
    // need updating.
    public Guid? OpportunityId { get; set; }

    /// <summary>The contact this activity is about, when known.</summary>
    public Guid? PersonId { get; set; }

    /// <summary>
    /// True when this row is the contact's own pre-deal activity being
    /// surfaced on a deal timeline rather than an activity logged against the
    /// deal itself. Lets the UI label it ("from contact") instead of implying
    /// it happened on this deal.
    /// </summary>
    public bool IsFromContact { get; set; }

    public string? Location { get; set; }
    public List<ActivityAttachmentResponse> Attachments { get; set; } = new();
}
