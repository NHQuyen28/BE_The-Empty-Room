using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IUserProfileService
{
    Task<User?> GetProfileAsync(string userId);
    Task<User> UpdateProfileAsync(string userId, string? displayName, string? bio);
    Task ChangePasswordAsync(string userId, string currentPassword, string newPassword);
}

