namespace TheEmptyRoom.Infrastructure.Exceptions;

public class AccountNotVerifiedException : Exception
{
    public string Email { get; }
    public string Username { get; }

    public AccountNotVerifiedException(string email, string username, string message = "Tài khoản chưa được kích hoạt. Vui lòng xác thực mã OTP gửi về email của bạn.") 
        : base(message)
    {
        Email = email;
        Username = username;
    }
}
