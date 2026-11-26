using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Configuration;

namespace TheEmptyRoom.Infrastructure.Ultilities;

public class EmailSender
{
    private readonly IConfiguration _configuration;

    public EmailSender(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public virtual async Task SendEmailAsync(string toEmail, string subject, string body)
    {
        var smtpServer = _configuration["EmailSettings:SmtpServer"] ?? "smtp.gmail.com";
        if (string.IsNullOrWhiteSpace(smtpServer)) smtpServer = "smtp.gmail.com";

        if (!int.TryParse(_configuration["EmailSettings:SmtpPort"], out var smtpPort) || smtpPort <= 0)
        {
            smtpPort = 587;
        }
        var senderEmail = _configuration["EmailSettings:SenderEmail"]?.Trim();
        var senderPassword = _configuration["EmailSettings:SenderPassword"]?.Replace(" ", "").Trim();
        var senderName = _configuration["EmailSettings:SenderName"]?.Trim();
        if (string.IsNullOrWhiteSpace(senderName)) senderName = "The Empty Room Security";

        // Fallback tự động nếu chưa đặt biến môi trường trên Render hoặc đang dính placeholder "?@gmail.com"
        if (string.IsNullOrWhiteSpace(senderEmail) || senderEmail.Contains("?") || string.IsNullOrWhiteSpace(senderPassword) || senderPassword.Contains("unknown"))
        {
            senderEmail = "nguyenhoangdungcubin@gmail.com";
            senderPassword = "mymsumqfbpgyqglt";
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
