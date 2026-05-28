using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class OrganizationMember
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int OrganizationId { get; set; }

    [MaxLength(20)]
    public string Role { get; set; } = "Member";
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public Organization Organization { get; set; } = null!;
}
