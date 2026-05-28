namespace MobileCRM.Models
{
    public class TaskRelationItinerary
    {
        public Guid Id { get; set; }
        public Guid ItineraryId { get; set; }
        public int TaskId { get; set; }
    }
}
