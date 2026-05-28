using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class Activity
{
    public int Id { get; set; }

    public int SalesPersonId { get; set; }

    public Guid OpportunityId { get; set; }

    [Required, MaxLength(20)]
    public string Type { get; set; } = string.Empty; // Call, Message, Meeting (legacy — kept for backward compat)

    // New maintainable activity type reference. Nullable while legacy Type column is still in use.
    public int? ActivityTypeId { get; set; }

    // Optional — clients may save an activity with just a type + image.
    [MaxLength(200)]
    public string? Subject { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    [MaxLength(200)]
    public string? Location { get; set; } // address name from device

    // Navigation
    public Opportunity Opportunity { get; set; } = null!;
    public User SalesPerson { get; set; } = null!;
    public ActivityType? ActivityType { get; set; }
    public ICollection<ActivityAttachment> Attachments { get; set; } = new List<ActivityAttachment>();
}
