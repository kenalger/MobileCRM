namespace MobileCRM.Models
{
    public class Task_Itinerary
    {
        public int Id { get; set; }
        public string Description { get; set; }
        public Guid? OpportunityId { get; set; } //relation to opportunity
        public DateTime Timestamp { get; set; }
        public int OrganizationId { get; set; } //relation to organization
        public string Status { get; set; } // Pending, completed
        public string Priority { get; set; } // low, medium, high, urgent
        public DateTime CompleteAt { get; set; }
        public int OwnerUserId { get; set; }
        public int CreatedByUserId { get; set; }
    }
}
