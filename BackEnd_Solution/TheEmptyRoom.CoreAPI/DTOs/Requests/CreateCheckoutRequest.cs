using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class CreateCheckoutRequest
{
    [Required]
    public string ItemKey { get; set; } = string.Empty;

    public decimal? Amount { get; set; }
    public long? ExpectedVersion { get; set; }
    public DateTime? ExpectedUpdatedAt { get; set; }
}
