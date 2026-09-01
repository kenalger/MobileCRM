namespace MobileCRM.DTOs;

public class UserDto
{
    public int Id { get; set; }
    public int? OrganizationId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? OrganizationName { get; set; }
    public bool IsEmailVerified { get; set; }

    // Lets the web client render the Super Admin space without a probe request.
    // UI hint only — every super-admin endpoint re-checks the DB server-side.
    public bool IsSuperAdmin { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
