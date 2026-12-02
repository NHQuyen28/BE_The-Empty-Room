using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class SsoExchangeRequest
{
    [Required]
    public string Code { get; set; } = string.Empty;
}
