namespace TheEmptyRoom.Infrastructure.Data;

public class PayOSSettings
{
    public const string SectionName = "PayOS";

    public string ClientId { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string ChecksumKey { get; set; } = string.Empty;
    public string DescriptionPrefix { get; set; } = "EMPTYROOM";
    public string ReturnUrl { get; set; } = "http://localhost:3000/payment";
    public string CancelUrl { get; set; } = "http://localhost:3000/payment";
    public string WebhookUrl { get; set; } = string.Empty;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(ChecksumKey);
}