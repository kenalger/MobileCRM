using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Opportunities;

public class OpportunityItemDTO
{
    public Guid? Id { get; set; }

    [Required, MaxLength(200)]
    public string ItemName { get; set; } = string.Empty;

    public decimal Quantity { get; set; }

    public decimal Price { get; set; }
}
