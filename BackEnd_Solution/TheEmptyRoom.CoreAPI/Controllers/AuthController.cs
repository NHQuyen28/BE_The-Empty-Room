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
    private readonly ILogger<AuthController> _logger;

    public AuthController(IAuthService authService, ILogger<AuthController> logger)
    {
        _authService = authService;
        _logger = logger;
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
               ApiResponse<object?>.Ok(null, "Registration successful. Please check your email for the verification code."));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in Register.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during registration."));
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
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in Login.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during login."));
        }
    }

    [HttpPost("verify-email")]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyOtpRequest request)
    {
        try
        {
            bool isValid = await _authService.VerifyEmailAsync(request.Email, request.OTPCode);
            if (!isValid)
                return BadRequest(ApiResponse<object>.Fail("Invalid, expired, or locked verification code."));

            return Ok(ApiResponse<string?>.Ok(null, "Email verified successfully! You can now log in."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in VerifyEmail.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during email verification."));
        }
    }

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        try
        {
            await _authService.GenerateAndSendOtpAsync(request.Email);
            return Ok(ApiResponse<string?>.Ok(null, "If the email is registered, an OTP has been sent."));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in ForgotPassword.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred while processing forgot password."));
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
                return BadRequest(ApiResponse<object>.Fail("Invalid, expired, or locked OTP."));
            }

            return Ok(ApiResponse<string?>.Ok(null, "OTP is valid."));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in VerifyOtp.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during OTP verification."));
        }
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        try
        {
            await _authService.ResetPasswordAsync(request.Email, request.OTPCode, request.NewPassword);
            return Ok(ApiResponse<string?>.Ok(null, "Password has been reset successfully."));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in ResetPassword.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during password reset."));
        }
    }

    [HttpPost("resend-verification-otp")]
    public async Task<IActionResult> ResendVerificationOtp([FromBody] ForgotPasswordRequest request)
    {
        try
        {
            await _authService.ResendVerificationOtpAsync(request.Email);
            return Ok(ApiResponse<string?>.Ok(null, "If the account exists and is unverified, a new OTP has been sent."));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in ResendVerificationOtp.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred while resending verification OTP."));
        }
    }

    [HttpPost("resend-forgot-password-otp")]
    public async Task<IActionResult> ResendForgotPasswordOtp([FromBody] ForgotPasswordRequest request)
    {
        try
        {
            await _authService.ResendForgotPasswordOtpAsync(request.Email);
            return Ok(ApiResponse<string?>.Ok(null, "If the email is registered, a new OTP has been sent."));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in ResendForgotPasswordOtp.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred while resending reset password OTP."));
        }
    }
}
