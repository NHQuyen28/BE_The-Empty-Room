namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class PagedResponse<T>
{
    public List<T> Items { get; set; } = new();
    public int Page { get; set; }
    public int Limit { get; set; }
    public long TotalItems { get; set; }
    public int TotalPages { get; set; }

    public static PagedResponse<T> Create(List<T> items, int page, int limit, long totalItems)
    {
        var totalPages = limit > 0 ? (int)Math.Ceiling((double)totalItems / limit) : 0;
        return new PagedResponse<T>
        {
            Items = items,
            Page = page,
            Limit = limit,
            TotalItems = totalItems,
            TotalPages = totalPages
        };
    }
}
