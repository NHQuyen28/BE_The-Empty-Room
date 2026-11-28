using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.Infrastructure.Services;

public class FileStorageService : IFileStorageService
{
    private readonly IWebHostEnvironment _environment;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp"
    };
    private const long MaxFileSizeInBytes = 5 * 1024 * 1024; // 5 MB

    public FileStorageService(IWebHostEnvironment environment)
    {
        _environment = environment;
    }

    public async Task<string> SaveImageAsync(IFormFile file)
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

        var webRootPath = _environment.WebRootPath;
        if (string.IsNullOrWhiteSpace(webRootPath))
        {
            webRootPath = Path.Combine(_environment.ContentRootPath, "wwwroot");
        }

        var uploadsFolder = Path.Combine(webRootPath, "images", "UploadPosts");
        if (!Directory.Exists(uploadsFolder))
        {
            Directory.CreateDirectory(uploadsFolder);
        }

        var uniqueFileName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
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
}
