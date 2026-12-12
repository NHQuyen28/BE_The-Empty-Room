using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class UpdateNewsPostRequest
{
    public string? Title { get; set; }

    [RegularExpression("^(patch|devlog)$", ErrorMessage = "Thể loại không hợp lệ (patch, devlog).")]
    public string? Category { get; set; }
    public string? Author { get; set; }
    public string? AuthorRole { get; set; }
    public string? Summary { get; set; }
    public string? BodyText { get; set; }
    public string? ImageUrl { get; set; }
    [RegularExpression("^(published|draft)$", ErrorMessage = "Trạng thái không hợp lệ (published, draft).")]
    public string? Status { get; set; }
    public bool? Pinned { get; set; }
}
