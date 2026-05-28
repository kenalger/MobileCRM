using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Itineraries;

public class ChangeItineraryStatusRequest
{
    [Required, MaxLength(20)]
    public string Status { get; set; } = string.Empty;
}
