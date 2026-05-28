namespace MobileCRM.Models
{
    public class Itinerary
    {
        public Guid Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public DateTime CreatedDate { get; set; }
        public int OwnerUserId { get; set; }
        public string Status { get; set; } //Planned / Ongoing / Completed / Cancelled
        public Guid? OpportunityId { get; set; }
        public int OrganizationId { get; set; } //relation to organization
    }
}
