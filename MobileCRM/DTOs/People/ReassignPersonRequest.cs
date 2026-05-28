namespace MobileCRM.DTOs.People;

public class ReassignPersonRequest
{
    /// <summary>
    /// User to assign as the new owner. Null = release the contact (mark
    /// unowned) so any member of the organization can claim it.
    /// </summary>
    public int? NewOwnerUserId { get; set; }
}
