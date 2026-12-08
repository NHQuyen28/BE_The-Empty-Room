namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class LogoutRequest
{
    /// <summary>
    /// Platform to log out from: "web" or "game". Defaults to the token's platform claim or "web".
    /// </summary>
    public string? Platform { get; set; }
}
