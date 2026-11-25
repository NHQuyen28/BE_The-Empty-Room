using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Exceptions;

public class UserBannedException : Exception
{
    public UserBanInfo? BanInfo { get; }

    public UserBannedException(UserBanInfo? banInfo, string message = "Tài khoản của bạn đã bị tạm khóa do vi phạm quy định.") 
        : base(message)
    {
        BanInfo = banInfo;
    }
}
