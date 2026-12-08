namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class VerifySkinForCheckoutResponse
{
    public bool CanPurchase { get; set; }
    public string Message { get; set; } = string.Empty;
}
