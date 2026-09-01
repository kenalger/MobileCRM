using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class Person
{
    public Guid Id { get; set; }

    public int OrganizationId { get; set; }

    // Nullable: a contact can be "unowned" (released to the org) when no
    // single salesperson is responsible for it. Unowned contacts surface
    // in every member's list so anyone can claim them via reassign-to-self.
    public int? OwnerUserId { get; set; }

    [MaxLength(20)]
    public string Status { get; set; } = "Contacted";

    [Required, MaxLength(100)]
    public string FirstName { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string LastName { get; set; } = string.Empty;

    // Nullable since 2026-06-22 (Skills/meta.md): a Messenger lead auto-created
    // from a Page conversation usually has no email yet. Existing UI flows
    // still supply one.
    [MaxLength(256)]
    public string? Email { get; set; }

    [MaxLength(30)]
    public string? Phone { get; set; }

    [MaxLength(200)]
    public string? CompanyName { get; set; }

    public int? SourceId { get; set; }

    // Facebook/Messenger PSID (page-scoped sender id) for contacts auto-created
    // from the Meta integration. Nullable — only Messenger-sourced contacts have
    // it. Used to dedupe returning customers: a repeat chat from the same PSID
    // reuses this contact instead of creating a duplicate. See META_HANDOFF.md.
    [MaxLength(64)]
    public string? FacebookId { get; set; }

    // Free-text notes about the contact (context, preferences, next steps).
    // Nullable/optional; surfaced on the contact detail record alongside the
    // activity timeline and linked deals.
    [MaxLength(4000)]
    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Organization Organization { get; set; } = null!;
    public User? OwnerUser { get; set; }
    public Source? Source { get; set; }
}
