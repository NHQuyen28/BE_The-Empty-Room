namespace TheEmptyRoom.Infrastructure.Exceptions;

/// <summary>
/// Thrown when an account is already logged in on the requested platform ("web" or "game").
/// </summary>
public class AccountAlreadyOnlineException : Exception
{
    public string Platform { get; }

    public AccountAlreadyOnlineException(string platform, string? message = null)
        : base(message ?? $"Tài khoản hiện đang đăng nhập trên {(platform == "game" ? "game" : "web")}. Không thể đăng nhập thêm phiên mới.")
    {
        Platform = platform;
    }
}
