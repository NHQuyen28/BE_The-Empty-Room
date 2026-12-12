using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using TheEmptyRoom.Infrastructure.Ultilities;

namespace TheEmptyRoom.Infrastructure.Services;

public class UserProfileService : IUserProfileService
{
    private readonly IUserRepository _userRepository;

    public UserProfileService(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    public async Task<User?> GetProfileAsync(string userId)
    {
        var user = await _userRepository.GetByIdAsync(userId);
        if (user != null)
        {
            await _userRepository.EnsureUserHasDefaultSkinAsync(user);
        }

        return user;
    }

    public async Task<User> UpdateProfileAsync(string userId, string? displayName, string? bio)
    {
        var updatedUser = await _userRepository.UpdateProfileFieldsAsync(userId, displayName, bio);
        if (updatedUser == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        return updatedUser;
    }

    public async Task ChangePasswordAsync(string userId, string currentPassword, string newPassword)
    {
        var user = await _userRepository.GetByIdAsync(userId);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        if (!PasswordHasher.VerifyPassword(currentPassword, user.Password))
        {
            throw new InvalidOperationException("Mật khẩu hiện tại không chính xác.");
        }

        if (PasswordHasher.VerifyPassword(newPassword, user.Password))
        {
            throw new InvalidOperationException("Mật khẩu mới không được trùng với mật khẩu cũ.");
        }

        var hashedPassword = PasswordHasher.HashPassword(newPassword);
        await _userRepository.UpdatePasswordAndRevokeSessionsAsync(userId, hashedPassword);
        user.Password = hashedPassword;
    }
}

