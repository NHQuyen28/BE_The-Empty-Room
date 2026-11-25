namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class VerifyOtpResponse
{
    public string Purpose { get; set; } = "register";
    public string? ResetToken { get; set; }
    public string? Token { get; set; }
    public UserResponse? User { get; set; }
}
