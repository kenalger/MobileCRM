namespace MobileCRM.DTOs.Common;

public class PagedResponse<T>
{
    public List<T> Items { get; set; } = new();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasNext => Page < TotalPages;
    public bool HasPrevious => Page > 1;

    // Sum of a domain-specific numeric field aggregated across the entire
    // filtered result set (not just the current page). Used by the Deals page
    // to show a running pipeline total — defaults to 0 for endpoints where the
    // concept doesn't apply.
    public decimal TotalAmount { get; set; }
}
