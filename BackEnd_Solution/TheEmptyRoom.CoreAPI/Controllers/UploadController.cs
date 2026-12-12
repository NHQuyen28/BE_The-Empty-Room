using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Authorize(Roles = "admin,ADMIN")]
[Route("api/upload")]
public class UploadController : ControllerBase
{
    private readonly IFileStorageService _fileStorageService;
    private readonly ILogger<UploadController>? _logger;

    public UploadController(IFileStorageService fileStorageService, ILogger<UploadController>? logger = null)
    {
        _fileStorageService = fileStorageService;
        _logger = logger;
    }

    [HttpPost("image")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ApiResponse<ImageUploadResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UploadImage(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            return BadRequest(ApiResponse<object>.Fail("Vui lòng đính kèm tệp hình ảnh."));
        }

        try
        {
            var url = await _fileStorageService.SaveImageAsync(file);
            return Ok(ApiResponse<ImageUploadResponse>.Ok(new ImageUploadResponse { Url = url }, "Tải lên hình ảnh thành công."));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Unexpected error uploading image '{FileName}'. TraceId={TraceId}", file.FileName, HttpContext?.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi hệ thống trong quá trình lưu trữ tệp. Vui lòng thử lại sau.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext?.TraceIdentifier));
        }
    }

    [HttpPost("skin-image")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ApiResponse<ImageUploadResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UploadSkinImage(
        IFormFile file,
        [FromForm] string? skinId = null,
        [FromQuery(Name = "skinId")] string? skinIdQuery = null)
    {
        if (file == null || file.Length == 0)
        {
            return BadRequest(ApiResponse<object>.Fail("Vui lòng đính kèm tệp hình ảnh."));
        }

        var resolvedSkinId = !string.IsNullOrWhiteSpace(skinId) ? skinId : skinIdQuery;
        if (string.IsNullOrWhiteSpace(resolvedSkinId))
        {
            return BadRequest(ApiResponse<object>.Fail("Vui lòng cung cấp mã skinId trước khi tải ảnh lên."));
        }

        try
        {
            var url = await _fileStorageService.SaveSkinImageAsync(file, resolvedSkinId);
            return Ok(ApiResponse<ImageUploadResponse>.Ok(new ImageUploadResponse { Url = url }, "Tải lên hình ảnh skin thành công."));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Unexpected error uploading skin image '{FileName}' for skin '{SkinId}'. TraceId={TraceId}", file.FileName, resolvedSkinId, HttpContext?.TraceIdentifier);
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail(
                    "Đã xảy ra lỗi hệ thống trong quá trình lưu trữ tệp. Vui lòng thử lại sau.",
                    errorCode: AuthErrorCodes.InternalServerError,
                    traceId: HttpContext?.TraceIdentifier));
        }
    }
}
