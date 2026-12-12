using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TheEmptyRoom.Infrastructure.Data;

namespace TheEmptyRoom.Infrastructure.Ultilities;

public class EmailSender
{
    public const string HttpClientName = "EmailSenderClient";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly EmailSettings _emailSettings;
    private readonly IConfiguration _configuration;
    private readonly ILogger<EmailSender> _logger;

    public EmailSender(
        IHttpClientFactory httpClientFactory,
        IOptions<EmailSettings> emailSettings,
        IConfiguration configuration,
        ILogger<EmailSender> logger)
    {
        _httpClientFactory = httpClientFactory;
        _emailSettings = emailSettings.Value;
        _configuration = configuration;
        _logger = logger;
    }

    private static string? CleanConfigValue(string? value)
    {
        var cleaned = value?.Trim().Trim('"').Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }

    public virtual async Task SendEmailAsync(string toEmail, string subject, string body)
    {
        var senderName = CleanConfigValue(_emailSettings.SenderName)
            ?? CleanConfigValue(_configuration["EmailSettings:SenderName"])
            ?? "The Empty Room Security";

        var googleScriptUrl = CleanConfigValue(_emailSettings.GoogleScriptUrl)
            ?? CleanConfigValue(_configuration["EmailSettings:GoogleScriptUrl"])
            ?? CleanConfigValue(_configuration["GOOGLE_SCRIPT_EMAIL_URL"])
            ?? CleanConfigValue(Environment.GetEnvironmentVariable("EmailSettings__GoogleScriptUrl"))
            ?? CleanConfigValue(Environment.GetEnvironmentVariable("GOOGLE_SCRIPT_EMAIL_URL"));

        var googleScriptSecret = CleanConfigValue(_emailSettings.GoogleScriptSecret)
            ?? CleanConfigValue(_configuration["EmailSettings:GoogleScriptSecret"])
            ?? CleanConfigValue(_configuration["GOOGLE_SCRIPT_EMAIL_SECRET"])
            ?? CleanConfigValue(Environment.GetEnvironmentVariable("EmailSettings__GoogleScriptSecret"))
            ?? CleanConfigValue(Environment.GetEnvironmentVariable("GOOGLE_SCRIPT_EMAIL_SECRET"));

        if (string.IsNullOrWhiteSpace(googleScriptUrl))
        {
            _logger.LogError("Email delivery aborted: EmailSettings:GoogleScriptUrl is not configured.");
            throw new InvalidOperationException("Email settings (EmailSettings:GoogleScriptUrl) are not configured.");
        }

        _logger.LogInformation("Sending email to {Recipient} via Google Apps Script HTTPS.", toEmail);

        var payload = new
        {
            secret = googleScriptSecret ?? string.Empty,
            to = toEmail.Trim(),
            subject,
            htmlBody = body,
            senderName
        };

        var httpClient = _httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, googleScriptUrl)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json"
            )
        };

        using var response = await httpClient.SendAsync(request);
        var responseText = await response.Content.ReadAsStringAsync();

        if (response.IsSuccessStatusCode && IsGoogleScriptSuccess(responseText))
        {
            _logger.LogInformation("Email successfully sent to {Recipient} via Google Apps Script.", toEmail);
            return;
        }

        var snippet = responseText.Length > 300 ? responseText[..300] : responseText;
        _logger.LogError(
            "Google Apps Script email delivery failed with HTTP {StatusCode}: {ResponseSnippet}",
            (int)response.StatusCode,
            snippet);
        throw new InvalidOperationException($"Google Apps Script email delivery failed (HTTP {(int)response.StatusCode}).");
    }

    private static bool IsGoogleScriptSuccess(string responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText)) return false;
        try
        {
            using var doc = JsonDocument.Parse(responseText);
            return doc.RootElement.TryGetProperty("ok", out var okProp)
                && okProp.ValueKind == JsonValueKind.True;
        }
        catch
        {
            return false;
        }
    }
}
