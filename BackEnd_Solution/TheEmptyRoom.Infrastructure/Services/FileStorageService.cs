using System.Net;
using System.Text.RegularExpressions;
using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.Infrastructure.Services;

public class FileStorageService : IFileStorageService
{
    private readonly IWebHostEnvironment _environment;
    private readonly CloudinarySettings _cloudinarySettings;
    private readonly ILogger<FileStorageService>? _logger;
    private readonly Cloudinary? _cloudinary;

    private static readonly Regex SafeSkinIdRegex = new(@"^[a-z0-9_-]{1,24}$", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp"
    };
    private const long MaxFileSizeInBytes = 10 * 1024 * 1024; // 10 MB

    public FileStorageService(
        IWebHostEnvironment environment,
        IOptions<CloudinarySettings>? cloudinaryOptions = null,
        ILogger<FileStorageService>? logger = null)
    {
        _environment = environment;
        _cloudinarySettings = cloudinaryOptions?.Value ?? new CloudinarySettings();
        _logger = logger;
        _cloudinary = CreateCloudinaryClient(_cloudinarySettings);
    }

    private static Cloudinary? CreateCloudinaryClient(CloudinarySettings settings)
    {
        if (settings.IsConfigured)
        {
            var account = new Account(
                settings.CloudName.Trim(),
                settings.ApiKey.Trim(),
                settings.ApiSecret.Trim());
            var client = new Cloudinary(account);
            client.Api.Secure = true;
            return client;
        }

        // Hỗ trợ thêm biến môi trường chuẩn CLOUDINARY_URL=cloudinary://api_key:api_secret@cloud_name
        var cloudinaryUrl = Environment.GetEnvironmentVariable("CLOUDINARY_URL");
        if (!string.IsNullOrWhiteSpace(cloudinaryUrl))
        {
            var client = new Cloudinary(cloudinaryUrl.Trim());
            client.Api.Secure = true;
            return client;
        }

        return null;
    }

    private string GetBaseFolder()
    {
        var baseFolder = (_cloudinarySettings.BaseFolder ?? "the-empty-room").Trim().Trim('/');
        return string.IsNullOrWhiteSpace(baseFolder) ? "the-empty-room" : baseFolder;
    }

    private static string ValidateImageAndGetExtension(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            throw new ArgumentException("Tệp tin không được để trống.");
        }

        if (file.Length > MaxFileSizeInBytes)
        {
            throw new ArgumentException("Dung lượng tệp vượt quá giới hạn cho phép (tối đa 10MB).");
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

    private async Task<string> UploadToCloudinaryAsync(IFormFile file, string folder)
    {
        if (_cloudinary == null)
        {
            throw new InvalidOperationException("Cloudinary chưa được cấu hình.");
        }

        await using var stream = file.OpenReadStream();
        var publicId = Guid.NewGuid().ToString("N");
        var uploadParams = new ImageUploadParams
        {
            File = new FileDescription(file.FileName, stream),
            Folder = folder,
            PublicId = publicId,
            Overwrite = false,
            UniqueFilename = false,
            UseFilename = false
        };

        var result = await _cloudinary.UploadAsync(uploadParams);
        if (result.Error != null)
        {
            throw new InvalidOperationException($"Cloudinary upload thất bại: {result.Error.Message}");
        }

        if (result.StatusCode != HttpStatusCode.OK && result.StatusCode != HttpStatusCode.Created)
        {
            throw new InvalidOperationException($"Cloudinary trả về mã lỗi HTTP {(int)result.StatusCode}.");
        }

        var secureUrl = result.SecureUrl?.ToString() ?? result.Url?.ToString();
        if (string.IsNullOrWhiteSpace(secureUrl))
        {
            throw new InvalidOperationException("Cloudinary không trả về URL hình ảnh hợp lệ.");
        }

        return secureUrl;
    }

    public async Task<string> SaveImageAsync(IFormFile file)
    {
        var extension = ValidateImageAndGetExtension(file);

        if (_cloudinary != null)
        {
            var folder = $"{GetBaseFolder()}/upload-posts";
            return await UploadToCloudinaryAsync(file, folder);
        }

        _logger?.LogWarning("Cloudinary chưa được cấu hình, sử dụng lưu trữ local wwwroot cho SaveImageAsync.");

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

        if (_cloudinary != null)
        {
            var folder = $"{GetBaseFolder()}/characters/multiplay-characters/{sanitizedSkinId}";
            return await UploadToCloudinaryAsync(file, folder);
        }

        _logger?.LogWarning("Cloudinary chưa được cấu hình, sử dụng lưu trữ local wwwroot cho SaveSkinImageAsync.");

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
