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

    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] JpegSignature = { 0xFF, 0xD8, 0xFF };
    private static readonly byte[] RiffSignature = { 0x52, 0x49, 0x46, 0x46 }; // "RIFF"
    private static readonly byte[] WebpSignature = { 0x57, 0x45, 0x42, 0x50 }; // "WEBP"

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

    internal static string ValidateImageAndGetExtension(IFormFile file)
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

        var normalizedExt = extension.ToLowerInvariant();
        ValidateImageMagicBytes(file, normalizedExt);
        return normalizedExt;
    }

    /// <summary>
    /// Verifies file header Magic Bytes (PNG, JPEG, WEBP) to prevent disguised malicious uploads (e.g. .exe renamed to .png).
    /// Always resets seekable stream position to 0 after inspecting the header.
    /// </summary>
    internal static void ValidateImageMagicBytes(IFormFile file, string normalizedExtension)
    {
        using var stream = file.OpenReadStream();
        if (stream == null)
        {
            throw new ArgumentException("Nội dung tệp không hợp lệ.");
        }
        var header = new byte[12];
        var bytesRead = 0;
        while (bytesRead < header.Length)
        {
            var read = stream.Read(header, bytesRead, header.Length - bytesRead);
            if (read == 0) break;
            bytesRead += read;
        }

        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        var isValid = normalizedExtension switch
        {
            ".png" => bytesRead >= PngSignature.Length &&
                      header.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature),
            ".jpg" or ".jpeg" => bytesRead >= JpegSignature.Length &&
                                 header.AsSpan(0, JpegSignature.Length).SequenceEqual(JpegSignature),
            ".webp" => bytesRead >= 12 &&
                       header.AsSpan(0, 4).SequenceEqual(RiffSignature) &&
                       header.AsSpan(8, 4).SequenceEqual(WebpSignature),
            _ => false
        };

        if (!isValid)
        {
            throw new ArgumentException("Nội dung tệp không khớp định dạng ảnh hợp lệ (PNG, JPG/JPEG, WEBP).");
        }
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

        return $"/images/characters/multiplay-characters/{sanitizedSkinId}/{uniqueFileName}";
    }
}
