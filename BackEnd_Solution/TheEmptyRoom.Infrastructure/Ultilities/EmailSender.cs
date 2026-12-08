using System.Net;
using System.Net.Mail;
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

    public virtual async Task SendEmailAsync(string toEmail, string subject, string body)
    {
        var senderEmail = _configuration["EmailSettings:SenderEmail"]?.Trim();
        var senderPassword = _configuration["EmailSettings:SenderPassword"]?.Replace(" ", "").Trim();
        var senderName = _configuration["EmailSettings:SenderName"]?.Trim();
        if (string.IsNullOrWhiteSpace(senderName)) senderName = "The Empty Room Security";

        // Fallback tự động nếu chưa đặt biến môi trường trên Render hoặc đang dính placeholder "?@gmail.com"
        if (string.IsNullOrWhiteSpace(senderEmail) || senderEmail.Contains("?"))
        {
            senderEmail = "nguyenhoangdungcubin@gmail.com";
        }
        if (string.IsNullOrWhiteSpace(senderPassword) || senderPassword.Contains("unknown"))
        {
            senderPassword = "mymsumqfbpgyqglt";
        }

        var brevoApiKey = _configuration["EmailSettings:BrevoApiKey"]?.Trim()
            ?? _configuration["BREVO_API_KEY"]?.Trim()
            ?? Environment.GetEnvironmentVariable("EmailSettings__BrevoApiKey")?.Trim()
            ?? Environment.GetEnvironmentVariable("BREVO_API_KEY")?.Trim();

        // 1. Ưu tiên gửi qua Brevo HTTP API (Port 443) nếu có API Key - Giải quyết triệt để việc Render Free chặn cổng SMTP 587
        if (!string.IsNullOrWhiteSpace(brevoApiKey))
        {
            Console.WriteLine($"[EMAIL_SENDING] Sending email to {toEmail} via Brevo HTTP API (Port 443) with sender '{senderEmail}'...");
            try
            {
                var payload = new
                {
                    sender = new { name = senderName, email = senderEmail },
                    to = new[] { new { email = toEmail.Trim() } },
                    subject = subject,
                    htmlContent = body
                };

                using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
                request.Headers.Add("api-key", brevoApiKey);
                request.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
                request.Content = new StringContent(
                    JsonSerializer.Serialize(payload),
                    Encoding.UTF8,
                    "application/json"
                );

                var response = await _httpClient.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    Console.WriteLine($"[EMAIL_SUCCESS] Verification email successfully sent to {toEmail} via Brevo API!");
                    return;
                }

                var errorContent = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"[BREVO_API_ERROR] Brevo API returned status {(int)response.StatusCode} ({response.StatusCode}): {errorContent}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[BREVO_HTTP_EXCEPTION] Failed to call Brevo API: {ex.Message}");
            }
        }

        // 2. Fallback sang SMTP (khi chạy Localhost hoặc nếu không cấu hình Brevo)
        var smtpServer = _configuration["EmailSettings:SmtpServer"] ?? "smtp.gmail.com";
        if (string.IsNullOrWhiteSpace(smtpServer)) smtpServer = "smtp.gmail.com";

        if (!int.TryParse(_configuration["EmailSettings:SmtpPort"], out var smtpPort) || smtpPort <= 0)
        {
            smtpPort = 587;
        }

        if (string.IsNullOrWhiteSpace(senderEmail) || string.IsNullOrWhiteSpace(senderPassword))
        {
            Console.WriteLine("[EMAIL_CONFIG_MISSING] EmailSettings:SenderEmail or SenderPassword is empty in environment variables.");
            throw new InvalidOperationException("Email settings (SenderEmail / SenderPassword) are not configured.");
        }

        using var client = new SmtpClient(smtpServer, smtpPort)
        {
            Credentials = new NetworkCredential(senderEmail, senderPassword),
            EnableSsl = true,
            Timeout = 10000 // 10 seconds timeout max
        };

        using var mailMessage = new MailMessage
        {
            From = new MailAddress(senderEmail, senderName),
            Subject = subject,
            Body = body,
            IsBodyHtml = true
        };
        mailMessage.To.Add(toEmail.Trim());

        Console.WriteLine($"[EMAIL_SENDING] Sending email to {toEmail} via {smtpServer}:{smtpPort} with account '{senderEmail}'...");
        await client.SendMailAsync(mailMessage);
        Console.WriteLine($"[EMAIL_SUCCESS] Verification email successfully sent to {toEmail}!");
    }
}
