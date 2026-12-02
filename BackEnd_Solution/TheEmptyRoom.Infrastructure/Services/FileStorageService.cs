using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.Infrastructure.Services;

public class FileStorageService : IFileStorageService
{
    private readonly IWebHostEnvironment _environment;
    private static readonly Regex SafeSkinIdRegex = new(@"^[a-z0-9_-]{1,24}$", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp"
    };
    private const long MaxFileSizeInBytes = 5 * 1024 * 1024; // 5 MB

    public FileStorageService(IWebHostEnvironment environment)
    {
        _environment = environment;
    }

    private static string ValidateImageAndGetExtension(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            throw new ArgumentException("Tệp tin không được để trống.");
        }

        if (file.Length > MaxFileSizeInBytes)
        {
            throw new ArgumentException("Dung lượng tệp vượt quá giới hạn cho phép (tối đa 5MB).");
        }

        var extension = Path.GetExtension(file.FileName);
        if (string.IsNullOrWhiteSpace(extension) || !AllowedExtensions.Contains(extension))
        {
            throw new ArgumentException("Định dạng tệp không hợp lệ. Chỉ chấp nhận các định dạng: PNG, JPG, JPEG, WEBP.");
        }

        return extension.ToLowerInvariant();
    }

    private string GetWebRootPath()
    {
        var webRootPath = _environment.WebRootPath;
        if (string.IsNullOrWhiteSpace(webRootPath))
        {
            webRootPath = Path.Combine(_environment.ContentRootPath, "wwwroot");
        }
        return webRootPath;
    }

    public async Task<string> SaveImageAsync(IFormFile file)
    {
        var extension = ValidateImageAndGetExtension(file);
        var webRootPath = GetWebRootPath();

        var uploadsFolder = Path.Combine(webRootPath, "images", "UploadPosts");
        if (!Directory.Exists(uploadsFolder))
        {
            Directory.CreateDirectory(uploadsFolder);
        }

        var uniqueFileName = $"{Guid.NewGuid():N}{extension}";
        var filePath = Path.Combine(uploadsFolder, uniqueFileName);

        using (var stream = new FileStream(filePath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        // Đồng bộ thêm vào FE public/images/UploadPosts nếu đang chạy dev local cùng repo
        try
        {
            var feUploadPostsDir = Path.GetFullPath(Path.Combine(
                _environment.ContentRootPath,
                "..", "..", "..", "FE_The-Empty-Room", "public", "images", "UploadPosts"));
            if (Directory.Exists(feUploadPostsDir))
            {
                var feFilePath = Path.Combine(feUploadPostsDir, uniqueFileName);
                File.Copy(filePath, feFilePath, overwrite: true);
            }
        }
        catch
        {
            // Bỏ qua nếu chạy trên môi trường deploy độc lập
        }

        return $"/images/UploadPosts/{uniqueFileName}";
    }

    public async Task<string> SaveSkinImageAsync(IFormFile file, string skinId)
    {
        var extension = ValidateImageAndGetExtension(file);

        if (string.IsNullOrWhiteSpace(skinId))
        {
            throw new ArgumentException("skinId không được để trống.");
        }

        var sanitizedSkinId = skinId.Trim().ToLowerInvariant();
        if (!SafeSkinIdRegex.IsMatch(sanitizedSkinId))
        {
            throw new ArgumentException("skinId không hợp lệ. Chỉ chấp nhận chữ thường, số, dấu gạch dưới (_) và gạch ngang (-), tối đa 24 ký tự.");
        }

        var webRootPath = GetWebRootPath();
        var skinFolder = Path.Combine(webRootPath, "images", "characters", "multiplay-characters", sanitizedSkinId);
        if (!Directory.Exists(skinFolder))
        {
            Directory.CreateDirectory(skinFolder);
        }

        var uniqueFileName = $"{Guid.NewGuid():N}{extension}";
        var filePath = Path.Combine(skinFolder, uniqueFileName);

        using (var stream = new FileStream(filePath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        // Đồng bộ thêm vào FE public/images/characters/multiplay-characters/{skinId} nếu đang chạy dev local cùng repo
        try
        {
            var fePublicDir = Path.GetFullPath(Path.Combine(
                _environment.ContentRootPath,
                "..", "..", "..", "FE_The-Empty-Room", "public"));
            if (Directory.Exists(fePublicDir))
            {
                var feSkinDir = Path.Combine(fePublicDir, "images", "characters", "multiplay-characters", sanitizedSkinId);
                if (!Directory.Exists(feSkinDir))
                {
                    Directory.CreateDirectory(feSkinDir);
                }
                var feFilePath = Path.Combine(feSkinDir, uniqueFileName);
                File.Copy(filePath, feFilePath, overwrite: true);
            }
        }
        catch
        {
            // Bỏ qua nếu chạy trên môi trường deploy độc lập
        }

        return $"/images/characters/multiplay-characters/{sanitizedSkinId}/{uniqueFileName}";
    }
}
