namespace TheEmptyRoom.Infrastructure.Ultilities;

public static class EmailTemplates
{
    public static string GenerateVerifyAccountEmail(string username, string otpCode)
    {
        return BuildTemplate(
            subBannerText: "[GIAO THỨC TIẾP NHẬN // KHỞI TẠO TÀI KHOẢN MỚI]",
            titleText: $"CHÀO MỪNG KHẢO SÁT VIÊN: {username}",
            descriptionText: "Hệ thống ghi nhận yêu cầu gia nhập mạng lưới khảo sát không gian dị thường The Empty Room. Để hoàn tất quy trình kiểm tra bảo mật và tự động kích hoạt tài khoản, vui lòng sử dụng mã xác thực OTP bên dưới:",
            otpCode: otpCode,
            warningText: "Tuyệt đối không chia sẻ mã này cho bất kỳ ai, bao gồm cả nhân sự thuộc Tổ chức TER. Nếu bạn không thực hiện yêu cầu đăng ký này, vui lòng bỏ qua thư này."
        );
    }

    public static string GenerateResetPasswordEmail(string username, string otpCode)
    {
        return BuildTemplate(
            subBannerText: "[TÁI CẤU HÌNH BẢO MẬT // CẤP LẠI MẬT MÃ]",
            titleText: $"YÊU CẦU ĐẶT LẠI MẬT KHẨU: {username}",
            descriptionText: "Hệ thống phát hiện yêu cầu khôi phục thông tin đăng nhập cho khảo sát viên. Để xác thực danh tính và tiếp tục bước đặt lại mật mã mới, vui lòng nhập mã xác thực bên dưới:",
            otpCode: otpCode,
            warningText: "Nếu bạn không yêu cầu đặt lại mật khẩu, tài khoản của bạn có thể đang bị ai đó cố gắng truy cập. Vui lòng đăng nhập và kiểm tra lại lịch sử bảo mật ngay lập tức."
        );
    }

    private static string BuildTemplate(
        string subBannerText,
        string titleText,
        string descriptionText,
        string otpCode,
        string warningText)
    {
        var formattedOtp = string.Join(" ", otpCode.ToCharArray());

        return $@"<!DOCTYPE html>
<html lang=""vi"">
<head>
    <meta charset=""UTF-8"">
    <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
    <title>THE EMPTY ROOM // PROTOCOL</title>
</head>
<body style=""margin: 0; padding: 0; background-color: #110f0b; font-family: 'Courier New', Courier, monospace, Arial, sans-serif; color: #faefa8; -webkit-font-smoothing: antialiased;"">
    <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""background-color: #110f0b; padding: 30px 10px;"">
        <tr>
            <td align=""center"">
                <!-- Wrapper Box Retro Terminal -->
                <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""max-width: 600px; background-color: #1e1b13; border: 2px solid #423a26; box-shadow: 0 0 25px rgba(0,0,0,0.85);"">
                    
                    <!-- Titlebar Retro Window -->
                    <tr>
                        <td style=""background-color: #2c271b; border-bottom: 2px solid #423a26; padding: 12px 18px;"">
                            <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"">
                                <tr>
                                    <td align=""left"" style=""font-size: 13px; font-weight: bold; color: #d1b460; letter-spacing: 1px;"">
                                        &gt; [THE EMPTY ROOM // DISPATCH GATEWAY]
                                    </td>
                                    <td align=""right"">
                                        <span style=""display: inline-block; background-color: #110f0b; border: 1px solid #423a26; padding: 4px 8px; font-size: 11px; color: #d1b460;"">
                                            <span style=""display: inline-block; width: 8px; height: 8px; background-color: #bf2619; border-radius: 50%; margin-right: 4px; vertical-align: middle;""></span>
                                            REC // LEVEL 0
                                        </span>
                                    </td>
                                </tr>
                            </table>
                        </td>
                    </tr>

                    <!-- Sub Banner (SCP Security Classification) -->
                    <tr>
                        <td style=""padding: 20px 24px 10px 24px;"">
                            <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""background-color: #2c271b; border: 1px solid #423a26; padding: 10px 14px;"">
                                <tr>
                                    <td style=""font-size: 12px; font-weight: bold; color: #d1b460; letter-spacing: 1px;"">
                                        {subBannerText}
                                    </td>
                                    <td align=""right"" style=""font-size: 11px; color: #8a7438;"">
                                        O5-CLEARANCE // CONFIDENTIAL
                                    </td>
                                </tr>
                            </table>
                        </td>
                    </tr>

                    <!-- Main Content -->
                    <tr>
                        <td style=""padding: 16px 24px 24px 24px;"">
                            <h2 style=""margin: 0 0 12px 0; font-size: 17px; color: #faefa8; letter-spacing: 1px; font-weight: bold;"">
                                {titleText}
                            </h2>
                            <p style=""margin: 0 0 16px 0; font-size: 13px; color: #d1b460; line-height: 1.6;"">
                                {descriptionText}
                            </p>

                            <!-- High-contrast OTP Terminal Box -->
                            <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""margin: 22px 0; background-color: #110f0b; border: 2px dashed #d1b460; text-align: center;"">
                                <tr>
                                    <td style=""padding: 24px 16px;"">
                                        <div style=""font-size: 11px; color: #8a7438; letter-spacing: 2px; margin-bottom: 8px; text-transform: uppercase;"">
                                            MÃ XÁC THỰC BẢO MẬT (OTP)
                                        </div>
                                        <div style=""font-size: 34px; font-weight: bold; color: #faefa8; letter-spacing: 8px; font-family: 'Courier New', Courier, monospace;"">
                                            {formattedOtp}
                                        </div>
                                        <div style=""font-size: 11px; color: #d1b460; margin-top: 10px; letter-spacing: 1px;"">
                                            [THỜI HẠN HIỆU LỰC: 10 PHÚT]
                                        </div>
                                    </td>
                                </tr>
                            </table>

                            <!-- Terminal Alert Warning -->
                            <table width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""background-color: #2b2518; border-left: 4px solid #bf2619; border-top: 1px solid #423a26; border-right: 1px solid #423a26; border-bottom: 1px solid #423a26; padding: 12px 16px; margin-top: 16px;"">
                                <tr>
                                    <td>
                                        <div style=""font-size: 12px; font-weight: bold; color: #bf2619; margin-bottom: 4px; letter-spacing: 1px;"">
                                            &gt; [CẢNH BÁO BẢO MẬT // SECURITY NOTICE]
                                        </div>
                                        <div style=""font-size: 12px; color: #faefa8; line-height: 1.5;"">
                                            {warningText}
                                        </div>
                                    </td>
                                </tr>
                            </table>

                        </td>
                    </tr>

                    <!-- Footer -->
                    <tr>
                        <td style=""background-color: #110f0b; border-top: 2px solid #423a26; padding: 16px 24px; text-align: center;"">
                            <div style=""font-size: 11px; font-weight: bold; color: #8a7438; letter-spacing: 2px; margin-bottom: 4px;"">
                                THE EMPTY ROOM // SURVEILLANCE &amp; RESEARCH DIVISION
                            </div>
                            <div style=""font-size: 10px; color: #574b26; letter-spacing: 1px;"">
                                AUTOMATED SECURITY DISPATCH // SECTOR-A // DO NOT REPLY DIRECTLY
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
