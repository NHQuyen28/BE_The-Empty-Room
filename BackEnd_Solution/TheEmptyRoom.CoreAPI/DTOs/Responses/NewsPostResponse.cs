using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class NewsPostResponse
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = "patch";
    public string Author { get; set; } = string.Empty;
    public string AuthorRole { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string BodyText { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public string Status { get; set; } = "draft";
    public bool Pinned { get; set; }
    public int ViewsCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public static NewsPostResponse FromEntity(NewsPost post) => new()
    {
        Id = post.Id ?? string.Empty,
        Title = post.Title,
        Category = post.Category,
        Author = post.Author,
        AuthorRole = post.AuthorRole,
        Summary = post.Summary,
        BodyText = post.BodyText,
        ImageUrl = post.ImageUrl,
        Status = post.Status,
        Pinned = post.Pinned,
        ViewsCount = post.ViewsCount,
        CreatedAt = post.CreatedAt,
        UpdatedAt = post.UpdatedAt
    };
}
