namespace TheEmptyRoom.Infrastructure.Exceptions;

/// <summary>
/// Thrown when an account is already logged in on the requested platform ("web" or "game").
/// For "game", supports OTP-verified session takeover so the rightful owner can disconnect the other device.
/// </summary>
public class AccountAlreadyOnlineException : Exception
{
    public string Platform { get; }
    public bool CanTakeover { get; }
    public bool RequiresOtp { get; }
    public string? MaskedEmail { get; }

    public AccountAlreadyOnlineException(
        string platform,
        string? message = null,
        bool canTakeover = false,
        bool requiresOtp = false,
        string? maskedEmail = null)
        : base(message ?? (platform == "game"
            ? "Tài khoản hiện đang đăng nhập trong game trên thiết bị khác. Vui lòng xác thực qua Email OTP để đăng xuất thiết bị cũ và đăng nhập."
            : "Tài khoản hiện đang đăng nhập trên trình duyệt web khác. Không thể đăng nhập thêm phiên web mới."))
    {
        Platform = platform;
        CanTakeover = canTakeover;
        RequiresOtp = requiresOtp;
        MaskedEmail = maskedEmail;
    }
}
