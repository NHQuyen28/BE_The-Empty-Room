namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class SsoCodeResponse
{
    public string Code { get; set; } = string.Empty;
    public int ExpiresInSeconds { get; set; }
}
