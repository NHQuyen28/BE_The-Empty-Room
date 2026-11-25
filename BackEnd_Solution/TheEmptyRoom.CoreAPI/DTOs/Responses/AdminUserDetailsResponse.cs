namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class AdminUserDetailsResponse
{
    public UserResponse User { get; set; } = new();
    public List<PaymentResponse> Orders { get; set; } = new();
}
