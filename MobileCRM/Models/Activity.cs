using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class Activity
{
    public int Id { get; set; }

    public int SalesPersonId { get; set; }

    /// <summary>
    /// Tenant key. Denormalized onto the activity itself since 2026-08-12 —
    /// before that, the org was only reachable by joining through Opportunity,
    /// which stops working once an activity can exist without a deal. Every
    /// activity query must filter on this.
    /// </summary>
    public int OrganizationId { get; set; }

    /// <summary>
    /// The deal this activity was logged against. NULL for a contact-level
    /// activity logged before the contact had any deal. At least one of
    /// OpportunityId / PersonId is always set (DB check constraint).
    /// </summary>
    public Guid? OpportunityId { get; set; }

    /// <summary>
    /// The contact this activity is about. Stamped from the deal's PersonId
    /// for deal activities, set directly for contact-level ones. Lets a
    /// contact's timeline be read without going through Opportunity, and lets
    /// a deal surface its contact's pre-deal history.
    /// </summary>
    public Guid? PersonId { get; set; }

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
    public Organization Organization { get; set; } = null!;
    public Opportunity? Opportunity { get; set; }
    public Person? Person { get; set; }
    public User SalesPerson { get; set; } = null!;
    public ActivityType? ActivityType { get; set; }
    public ICollection<ActivityAttachment> Attachments { get; set; } = new List<ActivityAttachment>();
}
