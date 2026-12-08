using Microsoft.AspNetCore.Http;

namespace TheEmptyRoom.Infrastructure.Interfaces;

public interface IFileStorageService
{
    Task<string> SaveImageAsync(IFormFile file);
    Task<string> SaveSkinImageAsync(IFormFile file, string skinId);
}
