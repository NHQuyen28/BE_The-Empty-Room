namespace TheEmptyRoom.CoreAPI.DTOs.Responses;

public class PaymentResponse
{
    public string Id { get; set; } = string.Empty;
    public long OrderCode { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public string ItemKey { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string PaymentGateway { get; set; } = "PayOS";
    public string? Description { get; set; }
    public string CheckoutUrl { get; set; } = string.Empty;
    public string? QrCode { get; set; }
    public string? Bin { get; set; }
    public string? AccountNumber { get; set; }
    public string? AccountName { get; set; }
    public string? TransactionRef { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiryTime { get; set; }
    public DateTime? PaidAt { get; set; }
    public string? Note { get; set; }
}