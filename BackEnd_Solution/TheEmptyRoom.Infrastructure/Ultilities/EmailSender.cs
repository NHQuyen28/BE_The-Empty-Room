using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace TheEmptyRoom.Infrastructure.Ultilities;

public class EmailSender
{
    private static readonly HttpClient _httpClient = new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private readonly IConfiguration _configuration;

    public EmailSender(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    private static string? CleanConfigValue(string? value)
    {
        var cleaned = value?.Trim().Trim('"').Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }

    public virtual async Task SendEmailAsync(string toEmail, string subject, string body)
    {
        var senderName = CleanConfigValue(_configuration["EmailSettings:SenderName"])
            ?? "The Empty Room Security";

        var googleScriptUrl = CleanConfigValue(_configuration["EmailSettings:GoogleScriptUrl"])
            ?? CleanConfigValue(_configuration["GOOGLE_SCRIPT_EMAIL_URL"])
            ?? CleanConfigValue(Environment.GetEnvironmentVariable("EmailSettings__GoogleScriptUrl"))
            ?? CleanConfigValue(Environment.GetEnvironmentVariable("GOOGLE_SCRIPT_EMAIL_URL"));

        var googleScriptSecret = CleanConfigValue(_configuration["EmailSettings:GoogleScriptSecret"])
            ?? CleanConfigValue(_configuration["GOOGLE_SCRIPT_EMAIL_SECRET"])
            ?? CleanConfigValue(Environment.GetEnvironmentVariable("EmailSettings__GoogleScriptSecret"))
            ?? CleanConfigValue(Environment.GetEnvironmentVariable("GOOGLE_SCRIPT_EMAIL_SECRET"));

        if (string.IsNullOrWhiteSpace(googleScriptUrl))
        {
            Console.WriteLine("[EMAIL_CONFIG_MISSING] EmailSettings:GoogleScriptUrl is not configured.");
            throw new InvalidOperationException("Email settings (EmailSettings:GoogleScriptUrl) are not configured.");
        }

        Console.WriteLine($"[EMAIL_SENDING] Sending email to {toEmail} via Google Apps Script HTTPS...");

        var payload = new
        {
            secret = googleScriptSecret ?? string.Empty,
            to = toEmail.Trim(),
            subject = subject,
            htmlBody = body,
            senderName = senderName
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, googleScriptUrl)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json"
            )
        };

        using var response = await _httpClient.SendAsync(request);
        var responseText = await response.Content.ReadAsStringAsync();

        if (response.IsSuccessStatusCode && IsGoogleScriptSuccess(responseText))
        {
            Console.WriteLine($"[EMAIL_SUCCESS] Email successfully sent to {toEmail} via Google Apps Script!");
            return;
        }

        var snippet = responseText.Length > 300 ? responseText[..300] : responseText;
        Console.WriteLine($"[GAS_EMAIL_ERROR] Google Apps Script returned status {(int)response.StatusCode}: {snippet}");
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
