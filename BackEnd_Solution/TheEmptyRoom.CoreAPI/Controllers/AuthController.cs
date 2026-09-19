using Microsoft.AspNetCore.Mvc;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    /// <summary>
    /// Register a new user account.
    /// </summary>
    [HttpPost("register")]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        if (!ModelState.IsValid)
        {
            var validationErrors = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .ToList();
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", validationErrors));
        }

        try
        {
            var user = await _authService.RegisterAsync(request.Username, request.Email, request.Password);


            return StatusCode(StatusCodes.Status201Created,
               ApiResponse<object>.Ok(null, "Registration successful. Please check your email for the verification code."));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// Authenticate a user with username/email and password.
    /// </summary>
    [HttpPost("login")]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        if (!ModelState.IsValid)
        {
            var validationErrors = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .ToList();
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", validationErrors));
        }

        try
        {
            var (user, token) = await _authService.LoginAsync(request.UsernameOrEmail, request.Password);

            var response = new AuthResponse
            {
                Id = user.Id ?? string.Empty,
                Username = user.Username,
                Email = user.Email,
                Token = token,
                CreatedAt = user.CreatedAt
            };

            return Ok(ApiResponse<AuthResponse>.Ok(response, "Login successful."));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(ApiResponse<object>.Fail(ex.Message));
        }
    }
    [HttpPost("verify-email")]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyOtpRequest request)
    {
        try
        {
            bool isValid = await _authService.VerifyEmailAsync(request.Email, request.OTPCode);
            if (!isValid) return BadRequest(new ApiResponse<string> { Success = false, Message = "Invalid or expired verification code." });

            return Ok(new ApiResponse<string> { Success = true, Message = "Email verified successfully! You can now log in." });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ApiResponse<string> { Success = false, Message = ex.Message });
        }
    }

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        try
        {
            await _authService.GenerateAndSendOtpAsync(request.Email);
            return Ok(new ApiResponse<string>
            {
                Success = true,
                Message = "If the email is registered, an OTP has been sent."
            });
        }
        catch (UnauthorizedAccessException)
        {
            // For security reasons, we don't reveal whether the email exists or not.
            return Ok(new ApiResponse<string>
            {
                Success = true,
                Message = "If the email is registered, an OTP has been sent."
            });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ApiResponse<string> { Success = false, Message = ex.Message });
        }
    }


    [HttpPost("verify-otp")]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequest request)
    {
        try
        {
            bool isValid = await _authService.VerifyOtpAsync(request.Email, request.OTPCode);
            if (!isValid)
            {
                return BadRequest(new ApiResponse<string> { Success = false, Message = "Invalid or expired OTP." });
            }

            return Ok(new ApiResponse<string> { Success = true, Message = "OTP is valid." });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ApiResponse<string> { Success = false, Message = ex.Message });
        }
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        try
        {
            await _authService.ResetPasswordAsync(request.Email, request.OTPCode, request.NewPassword);
            return Ok(new ApiResponse<string> { Success = true, Message = "Password has been reset successfully." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ApiResponse<string> { Success = false, Message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ApiResponse<string> { Success = false, Message = ex.Message });
        }
    }
    [HttpPost("resend-verification-otp")]
    public async Task<IActionResult> ResendVerificationOtp([FromBody] ForgotPasswordRequest request)
    {
        try
        {
            await _authService.ResendVerificationOtpAsync(request.Email);
            return Ok(new ApiResponse<string>
            {
                Success = true,
                Message = "If the account exists and is unverified, a new OTP has been sent."
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ApiResponse<string> { Success = false, Message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ApiResponse<string> { Success = false, Message = ex.Message });
        }
    }

    [HttpPost("resend-forgot-password-otp")]
    public async Task<IActionResult> ResendForgotPasswordOtp([FromBody] ForgotPasswordRequest request)
    {
        try
        {
            await _authService.ResendForgotPasswordOtpAsync(request.Email);
            return Ok(new ApiResponse<string>
            {
                Success = true,
                Message = "If the email is registered, a new OTP has been sent."
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ApiResponse<string> { Success = false, Message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ApiResponse<string> { Success = false, Message = ex.Message });
        }
    }

}
