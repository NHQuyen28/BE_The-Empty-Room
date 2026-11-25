namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class AdminUpdateUserRequest
{
    public string? Role { get; set; }
    public string? Status { get; set; }
    public string? Bio { get; set; }
    public string? DisplayName { get; set; }
}
