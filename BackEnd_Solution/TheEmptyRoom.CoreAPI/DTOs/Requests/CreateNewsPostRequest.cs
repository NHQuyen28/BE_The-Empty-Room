using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class CreateNewsPostRequest
{
    [Required(ErrorMessage = "Tiêu đề bài viết là bắt buộc.")]
    public string Title { get; set; } = string.Empty;

    public string? Subtitle { get; set; }

    [Required(ErrorMessage = "Thể loại bài viết là bắt buộc.")]
    [RegularExpression("^(patch|devlog|incident|community)$", ErrorMessage = "Thể loại không hợp lệ (patch, devlog, incident, community).")]
    public string Category { get; set; } = "patch";

    public string? Author { get; set; }
    public string? AuthorRole { get; set; }
    public string? ReadTime { get; set; }

    [Required(ErrorMessage = "Tóm tắt bài viết là bắt buộc.")]
    public string Summary { get; set; } = string.Empty;

    [Required(ErrorMessage = "Nội dung bài viết là bắt buộc.")]
    public string BodyText { get; set; } = string.Empty;

    public string? ImageUrl { get; set; }
    public string Status { get; set; } = "draft"; // draft | published
    public bool Pinned { get; set; } = false;
}
