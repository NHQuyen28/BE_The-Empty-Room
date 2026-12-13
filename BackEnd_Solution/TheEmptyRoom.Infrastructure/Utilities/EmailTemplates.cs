using System.Net;

namespace TheEmptyRoom.Infrastructure.Utilities;

public static class EmailTemplates
{
    public static string GenerateVerifyAccountEmail(string username, string otpCode)
    {
        var safeUsername = WebUtility.HtmlEncode(username ?? string.Empty);
        return BuildTemplate(
            subBannerText: "XÁC THỰC TÀI KHOẢN",
            titleText: $"Xin chào {safeUsername},",
            descriptionText: "Nhập mã OTP dưới đây để kích hoạt tài khoản The Empty Room của bạn:",
            otpCode: otpCode,
            warningText: "Không chia sẻ mã này cho bất kỳ ai. Bỏ qua email này nếu bạn không đăng ký."
        );
    }

    public static string GenerateResetPasswordEmail(string username, string otpCode)
    {
        var safeUsername = WebUtility.HtmlEncode(username ?? string.Empty);
        return BuildTemplate(
            subBannerText: "ĐẶT LẠI MẬT KHẨU",
            titleText: $"Xin chào {safeUsername},",
            descriptionText: "Nhập mã OTP dưới đây để tiếp tục đặt lại mật khẩu tài khoản của bạn:",
            otpCode: otpCode,
            warningText: "Không chia sẻ mã này cho bất kỳ ai. Nếu không phải bạn yêu cầu, hãy kiểm tra lại tài khoản ngay."
        );
    }

    public static string GenerateSessionTakeoverEmail(string username, string otpCode)
    {
        var safeUsername = WebUtility.HtmlEncode(username ?? string.Empty);
        return BuildTemplate(
            subBannerText: "XÁC THỰC ĐĂNG NHẬP GAME",
            titleText: $"Cảnh báo đăng nhập — {safeUsername},",
            descriptionText: "Có yêu cầu đăng nhập game từ thiết bị khác trong khi tài khoản của bạn đang trực tuyến. Nhập mã OTP dưới đây để đăng xuất thiết bị cũ và tiếp tục vào game:",
            otpCode: otpCode,
            warningText: "Nếu KHÔNG PHẢI bạn thực hiện yêu cầu này, TUYỆT ĐỐI không chia sẻ mã OTP và hãy đổi mật khẩu tài khoản ngay lập tức."
        );
    }

    private static string BuildTemplate(
        string subBannerText,
        string titleText,
        string descriptionText,
        string otpCode,
        string warningText)
    {
        var formattedOtp = WebUtility.HtmlEncode((otpCode ?? string.Empty).Trim());

        return $@"<!DOCTYPE html>
<html lang=""vi"">
<head>
    <meta charset=""UTF-8"">
    <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
    <title>The Empty Room - Mã xác thực</title>
</head>
<body style=""margin: 0; padding: 0; background-color: #110f0b; font-family: Arial, Helvetica, sans-serif; color: #faefa8; -webkit-font-smoothing: antialiased;"">
    <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""background-color: #110f0b; padding: 30px 10px;"">
        <tr>
            <td align=""center"">
                <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""max-width: 560px; background-color: #1e1b13; border: 2px solid #423a26; box-shadow: 0 0 25px rgba(0,0,0,0.85);"">

                    <!-- Header -->
                    <tr>
                        <td style=""background-color: #2c271b; border-bottom: 2px solid #423a26; padding: 14px 20px;"">
                            <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"">
                                <tr>
                                    <td align=""left"" style=""font-size: 14px; font-weight: bold; color: #d1b460; letter-spacing: 1px;"">
                                        THE EMPTY ROOM
                                    </td>
                                    <td align=""right"" style=""font-size: 11px; font-weight: bold; color: #8a7438; letter-spacing: 1px;"">
                                        {subBannerText}
                                    </td>
                                </tr>
                            </table>
                        </td>
                    </tr>

                    <!-- Nội dung chính -->
                    <tr>
                        <td style=""padding: 24px;"">
                            <h2 style=""margin: 0 0 10px 0; font-size: 17px; color: #faefa8; font-weight: bold;"">
                                {titleText}
                            </h2>
                            <p style=""margin: 0 0 18px 0; font-size: 14px; color: #d1b460; line-height: 1.6;"">
                                {descriptionText}
                            </p>

                            <!-- Khung mã OTP -->
                            <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""margin: 20px 0; background-color: #110f0b; border: 2px dashed #d1b460; text-align: center;"">
                                <tr>
                                    <td style=""padding: 22px 16px;"">
                                        <div style=""font-size: 11px; color: #8a7438; letter-spacing: 1px; margin-bottom: 8px;"">
                                            MÃ OTP CỦA BẠN
                                        </div>
                                        <div style=""font-size: 34px; font-weight: bold; color: #faefa8; letter-spacing: 8px; padding-left: 8px; font-family: 'Courier New', Courier, monospace;"">
                                            {formattedOtp}
                                        </div>
                                        <div style=""font-size: 12px; color: #d1b460; margin-top: 10px;"">
                                            Có hiệu lực trong 10 phút
                                        </div>
                                    </td>
                                </tr>
                            </table>

                            <!-- Lưu ý bảo mật -->
                            <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""background-color: #2b2518; border-left: 4px solid #bf2619; border-top: 1px solid #423a26; border-right: 1px solid #423a26; border-bottom: 1px solid #423a26;"">
                                <tr>
                                    <td style=""padding: 12px 14px;"">
                                        <div style=""font-size: 12px; font-weight: bold; color: #bf2619; margin-bottom: 4px;"">
                                            Lưu ý bảo mật
                                        </div>
                                        <div style=""font-size: 13px; color: #faefa8; line-height: 1.5;"">
                                            {warningText}
                                        </div>
                                    </td>
                                </tr>
                            </table>
                        </td>
                    </tr>

                    <!-- Chân trang -->
                    <tr>
                        <td style=""background-color: #110f0b; border-top: 2px solid #423a26; padding: 14px 20px; text-align: center;"">
                            <div style=""font-size: 11px; color: #8a7438;"">
                                Email tự động từ The Empty Room, vui lòng không phản hồi.
                            </div>
                        </td>
                    </tr>

                </table>
            </td>
        </tr>
    </table>
</body>
</html>";
    }
}
