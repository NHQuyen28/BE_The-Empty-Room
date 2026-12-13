using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Exceptions;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.CoreAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly ISessionService _sessionService;
    private readonly ISsoService _ssoService;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        IAuthService authService,
        ISessionService sessionService,
        ISsoService ssoService,
        ILogger<AuthController> logger)
    {
        _authService = authService;
        _sessionService = sessionService;
        _ssoService = ssoService;
        _logger = logger;
    }

    /// <summary>
    /// Register a new user account.
    /// </summary>
    [HttpPost("register")]
    [EnableRateLimiting("auth-limiter")]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", ExtractModelErrors()));
        }

        try
        {
            await _authService.RegisterAsync(request.Username, request.Email, request.Password);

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
    [EnableRateLimiting("auth-limiter")]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(AuthErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(AuthErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", ExtractModelErrors()));
        }

        try
        {
            var (user, token) = await _authService.LoginAsync(request.UsernameOrEmail, request.Password, request.Platform, request.DeviceId);
            return Ok(ApiResponse<AuthResponse>.Ok(BuildAuthResponse(user, token), "Login successful."));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (AccountAlreadyOnlineException ex)
        {
            return StatusCode(StatusCodes.Status409Conflict, new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.AlreadyOnline,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                Platform = ex.Platform,
                CanTakeover = ex.CanTakeover,
                RequiresOtp = ex.RequiresOtp,
                MaskedEmail = ex.MaskedEmail
            });
        }
        catch (UserBannedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.AuthBanned,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                BanInfo = ex.BanInfo
            });
        }
        catch (AccountNotVerifiedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.AuthUnverified,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                RequiresVerification = true,
                Email = ex.Email,
                Username = ex.Username
            });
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

    /// <summary>
    /// Request an Email OTP to verify taking over an active "game" session from another device.
    /// Web-to-Web takeover is intentionally blocked.
    /// </summary>
    [HttpPost("request-takeover-otp")]
    [EnableRateLimiting("otp-limiter")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(AuthErrorResponse), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RequestTakeoverOtp([FromBody] RequestTakeoverOtpRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", ExtractModelErrors()));
        }

        try
        {
            var maskedEmail = await _authService.RequestSessionTakeoverOtpAsync(
                request.UsernameOrEmail,
                request.Password,
                request.Platform);

            return Ok(ApiResponse<object>.Ok(
                new { maskedEmail },
                $"Mã xác thực đăng nhập đã được gửi đến {maskedEmail}."));
        }
        catch (UserBannedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.AuthBanned,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                BanInfo = ex.BanInfo
            });
        }
        catch (AccountNotVerifiedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.AuthUnverified,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                RequiresVerification = true,
                Email = ex.Email,
                Username = ex.Username
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(ApiResponse<object>.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in RequestTakeoverOtp. TraceId={TraceId}", HttpContext.TraceIdentifier);
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred while sending takeover OTP.", errorCode: AuthErrorCodes.InternalServerError, traceId: HttpContext.TraceIdentifier));
        }
    }

    /// <summary>
    /// Confirms the Email OTP to take over an active "game" session, issuing a new JWT and invalidating the old device's session.
    /// </summary>
    [HttpPost("confirm-takeover")]
    [EnableRateLimiting("otp-limiter")]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(AuthErrorResponse), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ConfirmTakeover([FromBody] ConfirmTakeoverRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", ExtractModelErrors()));
        }

        try
        {
            var (user, token) = await _authService.ConfirmSessionTakeoverAsync(
                request.UsernameOrEmail,
                request.Password,
                request.OTPCode,
                request.Platform,
                request.DeviceId);

            return Ok(ApiResponse<AuthResponse>.Ok(
                BuildAuthResponse(user, token),
                "Xác thực thành công. Thiết bị cũ đã bị đăng xuất."));
        }
        catch (UserBannedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.AuthBanned,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                BanInfo = ex.BanInfo
            });
        }
        catch (AccountNotVerifiedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.AuthUnverified,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                RequiresVerification = true,
                Email = ex.Email,
                Username = ex.Username
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(ApiResponse<object>.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in ConfirmTakeover. TraceId={TraceId}", HttpContext.TraceIdentifier);
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during session takeover.", errorCode: AuthErrorCodes.InternalServerError, traceId: HttpContext.TraceIdentifier));
        }
    }

    /// <summary>
    /// Unified OTP verification endpoint supporting both registration activation and password reset.
    /// purpose: "register" (returns Token + User) or "reset_password" (returns ResetToken).
    /// </summary>
    [HttpPost("verify-otp")]
    [EnableRateLimiting("otp-limiter")]
    [ProducesResponseType(typeof(ApiResponse<VerifyOtpResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", ExtractModelErrors()));
        }

        try
        {
            var purpose = string.IsNullOrWhiteSpace(request.Purpose) ? "register" : request.Purpose.Trim();
            var result = await _authService.ProcessVerifyOtpAsync(request.Email, request.OTPCode, purpose, request.Platform);

            if (string.Equals(purpose, "reset_password", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(result.ResetToken))
                {
                    return BadRequest(ApiResponse<object>.Fail("Invalid, expired, or locked OTP."));
                }

                return Ok(ApiResponse<VerifyOtpResponse>.Ok(new VerifyOtpResponse
                {
                    Purpose = "reset_password",
                    ResetToken = result.ResetToken
                }, "OTP verified successfully. You can now reset your password."));
            }
            else
            {
                if (result.User == null || string.IsNullOrEmpty(result.Token))
                {
                    return BadRequest(ApiResponse<object>.Fail("Invalid, expired, or locked verification code."));
                }

                return Ok(ApiResponse<VerifyOtpResponse>.Ok(new VerifyOtpResponse
                {
                    Purpose = "register",
                    Token = result.Token,
                    User = MapToUserResponse(result.User)
                }, "Account verified successfully! Welcome to The Empty Room."));
            }
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in VerifyOtp.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during OTP verification."));
        }
    }

    /// <summary>
    /// Log out the current user from the JWT's signed platform claim ("web" or "game"), clearing the online flag.
    /// Body platform is intentionally ignored to prevent cross-platform session tampering.
    /// </summary>
    [Authorize]
    [HttpPost("logout")]
    [ProducesResponseType(typeof(ApiResponse<string?>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AuthErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout([FromBody] LogoutRequest? request = null)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var platform = User.FindFirstValue("platform");
        var sessionId = User.FindFirstValue(JwtRegisteredClaimNames.Jti);

        if (string.IsNullOrWhiteSpace(currentUserId) ||
            string.IsNullOrWhiteSpace(platform) ||
            string.IsNullOrWhiteSpace(sessionId))
        {
            return Unauthorized(new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.SessionRevoked,
                Code = AuthErrorCodes.SessionRevoked,
                Message = "User identity or session claims are missing.",
                Errors = new List<string> { "User identity or session claims are missing." }
            });
        }

        try
        {
            await _sessionService.LogoutAsync(currentUserId, platform, sessionId);
            return Ok(ApiResponse<string?>.Ok(null, "Logged out successfully."));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in Logout.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during logout."));
        }
    }

    /// <summary>
    /// Refresh the online heartbeat timestamp for the current JWT's signed platform session.
    /// </summary>
    [Authorize]
    [HttpPost("heartbeat")]
    [ProducesResponseType(typeof(ApiResponse<string?>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AuthErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Heartbeat([FromBody] LogoutRequest? request = null)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var platform = User.FindFirstValue("platform");
        var sessionId = User.FindFirstValue(JwtRegisteredClaimNames.Jti);

        if (string.IsNullOrWhiteSpace(currentUserId) ||
            string.IsNullOrWhiteSpace(platform) ||
            string.IsNullOrWhiteSpace(sessionId))
        {
            return Unauthorized(new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.SessionRevoked,
                Code = AuthErrorCodes.SessionRevoked,
                Message = "User identity or session claims are missing.",
                Errors = new List<string> { "User identity or session claims are missing." }
            });
        }

        try
        {
            var isActive = await _sessionService.HeartbeatAsync(currentUserId, platform, sessionId);
            if (!isActive)
            {
                const string revokedMessage = "Phiên đăng nhập đã hết hạn hoặc bị thay thế bởi thiết bị khác.";
                return Unauthorized(new AuthErrorResponse
                {
                    Success = false,
                    ErrorCode = AuthErrorCodes.SessionRevoked,
                    Code = AuthErrorCodes.SessionRevoked,
                    Message = revokedMessage,
                    Errors = new List<string> { revokedMessage }
                });
            }

            return Ok(ApiResponse<string?>.Ok(null, "Heartbeat updated."));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in Heartbeat.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during heartbeat."));
        }
    }

    /// <summary>
    /// Request password reset OTP.
    /// </summary>
    [HttpPost("forgot-password")]
    [EnableRateLimiting("otp-limiter")]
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

    /// <summary>
    /// Reset password using ResetToken (v1.3.0) or fallback OTPCode.
    /// </summary>
    [HttpPost("reset-password")]
    [EnableRateLimiting("otp-limiter")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", ExtractModelErrors()));
        }

        var tokenOrOtp = !string.IsNullOrWhiteSpace(request.ResetToken)
            ? request.ResetToken
            : request.OTPCode;

        if (string.IsNullOrWhiteSpace(tokenOrOtp))
        {
            return BadRequest(ApiResponse<object>.Fail("ResetToken or OTPCode is required."));
        }

        try
        {
            await _authService.ResetPasswordAsync(request.Email, tokenOrOtp, request.NewPassword);
            return Ok(ApiResponse<string?>.Ok(null, "Password has been reset successfully. Please log in with your new password."));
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

    /// <summary>
    /// Resend OTP for email verification.
    /// </summary>
    [HttpPost("resend-verification-otp")]
    [EnableRateLimiting("otp-limiter")]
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

    /// <summary>
    /// Resend OTP for forgot password.
    /// </summary>
    [HttpPost("resend-forgot-password-otp")]
    [EnableRateLimiting("otp-limiter")]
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

    /// <summary>
    /// Issues a short-lived, single-use SSO handoff code for the currently authenticated user
    /// so the game client can open the Web Store pre-authenticated without exposing the JWT in the URL.
    /// </summary>
    [Authorize]
    [HttpPost("sso-code")]
    [EnableRateLimiting("auth-limiter")]
    [ProducesResponseType(typeof(ApiResponse<SsoCodeResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> CreateSsoCode()
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));
        }

        try
        {
            var (code, expiresInSeconds) = await _ssoService.IssueSsoCodeAsync(currentUserId);

            return Ok(ApiResponse<SsoCodeResponse>.Ok(new SsoCodeResponse
            {
                Code = code,
                ExpiresInSeconds = expiresInSeconds
            }, "SSO code generated."));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in CreateSsoCode.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during SSO code generation."));
        }
    }

    /// <summary>
    /// Exchanges a single-use SSO handoff code for a Web platform JWT and user profile.
    /// </summary>
    [HttpPost("sso-exchange")]
    [EnableRateLimiting("auth-limiter")]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(AuthErrorResponse), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ExchangeSsoCode([FromBody] SsoExchangeRequest request)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(request.Code))
        {
            return BadRequest(ApiResponse<object>.Fail("SSO code is required."));
        }

        try
        {
            var (user, token) = await _ssoService.ExchangeSsoCodeAsync(request.Code);
            return Ok(ApiResponse<AuthResponse>.Ok(BuildAuthResponse(user, token), "SSO login successful."));
        }
        catch (UserBannedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.AuthBanned,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                BanInfo = ex.BanInfo
            });
        }
        catch (AccountNotVerifiedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new AuthErrorResponse
            {
                Success = false,
                ErrorCode = AuthErrorCodes.AuthUnverified,
                Message = ex.Message,
                Errors = new List<string> { ex.Message },
                RequiresVerification = true,
                Email = ex.Email,
                Username = ex.Username
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in ExchangeSsoCode.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                ApiResponse<object>.Fail("An unexpected error occurred during SSO exchange."));
        }
    }

    private List<string> ExtractModelErrors() =>
        ModelState.Values
            .SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage)
            .ToList();

    private static UserResponse MapToUserResponse(User user) => new()
    {
        Id = user.Id ?? string.Empty,
        Username = user.Username,
        DisplayName = user.DisplayName ?? user.Username,
        Email = user.Email,
        Bio = user.Bio,
        Role = user.Role,
        Status = user.Status,
        IsWebOnline = user.IsWebOnline,
        IsGameOnline = user.IsGameOnline,
        OwnedItemKeys = user.OwnedItemKeys ?? new List<string>(),
        TotalSpent = user.TotalSpent,
        OrderCount = user.OrderCount,
        CreatedAt = user.CreatedAt,
        LastLogin = user.LastLogin,
        BanInfo = user.BanInfo
    };

    private static AuthResponse BuildAuthResponse(User user, string token) => new()
    {
        Id = user.Id ?? string.Empty,
        Username = user.Username,
        DisplayName = user.DisplayName ?? user.Username,
        Email = user.Email,
        Role = user.Role,
        Status = user.Status,
        Token = token,
        User = MapToUserResponse(user),
        CreatedAt = user.CreatedAt
    };
}
