namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class VerifySkinForCheckoutRequest
{
    public decimal? ExpectedPrice { get; set; }
    public long? ExpectedVersion { get; set; }
    public DateTime? ExpectedUpdatedAt { get; set; }
}
