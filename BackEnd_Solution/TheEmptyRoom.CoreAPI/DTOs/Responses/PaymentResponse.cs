namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class PaymentResponse
{
    public string Id { get; set; } = string.Empty;
    public long OrderCode { get; set; }
    public decimal Amount { get; set; }
    public string CheckoutUrl { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime? PaidAt { get; set; }
}