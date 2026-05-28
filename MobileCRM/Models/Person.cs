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

    [Required, MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(30)]
    public string? Phone { get; set; }

    [MaxLength(200)]
    public string? CompanyName { get; set; }

    public int? SourceId { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Organization Organization { get; set; } = null!;
    public User? OwnerUser { get; set; }
    public Source? Source { get; set; }
}
