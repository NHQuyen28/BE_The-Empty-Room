using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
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
    private const int SsoCodeTtlSeconds = 60;
    private const string SsoCacheKeyPrefix = "sso_handoff:";
    private static readonly object SsoCodeLock = new();

    private readonly IAuthService _authService;
    private readonly IUserRepository _userRepository;
    private readonly IGameActionStore _gameActionStore;
    private readonly IMemoryCache _memoryCache;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        IAuthService authService,
        IUserRepository userRepository,
        IGameActionStore gameActionStore,
        IMemoryCache memoryCache,
        ILogger<AuthController> logger)
    {
        _authService = authService;
        _userRepository = userRepository;
        _gameActionStore = gameActionStore;
        _memoryCache = memoryCache;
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
    [EnableRateLimiting("auth-limiter")]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(object), StatusCodes.Status409Conflict)]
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
            var (user, token) = await _authService.LoginAsync(request.UsernameOrEmail, request.Password, request.Platform);

            var userResponse = new UserResponse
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

            var response = new AuthResponse
            {
                Id = user.Id ?? string.Empty,
                Username = user.Username,
                DisplayName = user.DisplayName ?? user.Username,
                Email = user.Email,
                Role = user.Role,
                Status = user.Status,
                Token = token,
                User = userResponse,
                CreatedAt = user.CreatedAt
            };

            return Ok(ApiResponse<AuthResponse>.Ok(response, "Login successful."));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (AccountAlreadyOnlineException ex)
        {
            return StatusCode(StatusCodes.Status409Conflict, new
            {
                success = false,
                message = ex.Message,
                platform = ex.Platform
            });
        }
        catch (UserBannedException ex)
        {
            // Ban check: HTTP 403 Forbidden with banInfo
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                message = ex.Message,
                banInfo = ex.BanInfo
            });
        }
        catch (AccountNotVerifiedException ex)
        {
            // Chuyển hướng người dùng sang trang xác thực OTP
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                requiresVerification = true,
                email = ex.Email,
                username = ex.Username,
                message = ex.Message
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
            var validationErrors = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .ToList();
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", validationErrors));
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

                var userResponse = new UserResponse
                {
                    Id = result.User.Id ?? string.Empty,
                    Username = result.User.Username,
                    DisplayName = result.User.DisplayName ?? result.User.Username,
                    Email = result.User.Email,
                    Bio = result.User.Bio,
                    Role = result.User.Role,
                    Status = result.User.Status,
                    IsWebOnline = result.User.IsWebOnline,
                    IsGameOnline = result.User.IsGameOnline,
                    OwnedItemKeys = result.User.OwnedItemKeys ?? new List<string>(),
                    TotalSpent = result.User.TotalSpent,
                    OrderCount = result.User.OrderCount,
                    CreatedAt = result.User.CreatedAt,
                    LastLogin = result.User.LastLogin,
                    BanInfo = result.User.BanInfo
                };

                return Ok(ApiResponse<VerifyOtpResponse>.Ok(new VerifyOtpResponse
                {
                    Purpose = "register",
                    Token = result.Token,
                    User = userResponse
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
    /// Log out the current user from the specified platform ("web" or "game"), clearing the online flag.
    /// </summary>
    [Authorize]
    [HttpPost("logout")]
    [ProducesResponseType(typeof(ApiResponse<string?>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout([FromBody] LogoutRequest? request = null)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));
        }

        var platform = !string.IsNullOrWhiteSpace(request?.Platform)
            ? request.Platform
            : User.FindFirstValue("platform");
        var sessionId = User.FindFirstValue(JwtRegisteredClaimNames.Jti);

        try
        {
            await _authService.LogoutAsync(currentUserId, platform, sessionId);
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
    /// Refresh the online heartbeat timestamp for the current game session and deliver any pending return-to-game action for Unity.
    /// </summary>
    [Authorize]
    [HttpPost("heartbeat")]
    [ProducesResponseType(typeof(ApiResponse<HeartbeatResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Heartbeat([FromBody] LogoutRequest? request = null)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));
        }

        var platform = !string.IsNullOrWhiteSpace(request?.Platform)
            ? request.Platform
            : User.FindFirstValue("platform");
        var sessionId = User.FindFirstValue(JwtRegisteredClaimNames.Jti);

        try
        {
            var normalizedPlatform = LoginPlatform.Normalize(platform);
            var isActive = await _authService.HeartbeatAsync(currentUserId, normalizedPlatform, sessionId);
            if (!isActive)
            {
                return Unauthorized(new
                {
                    success = false,
                    code = "SESSION_REVOKED",
                    message = "Phiên đăng nhập đã hết hạn hoặc bị thay thế bởi thiết bị khác."
                });
            }

            PendingGameActionDto? pendingGameActionDto = null;
            if (normalizedPlatform == LoginPlatform.Game)
            {
                var pendingAction = _gameActionStore.ConsumePendingAction(currentUserId);
                if (pendingAction != null)
                {
                    var user = await _userRepository.GetByIdAsync(currentUserId);
                    var ownedItemKeys = user?.OwnedItemKeys != null
                        ? new List<string>(user.OwnedItemKeys)
                        : new List<string>();

                    if (!string.IsNullOrWhiteSpace(pendingAction.ItemKey) &&
                        !ownedItemKeys.Contains(pendingAction.ItemKey, StringComparer.OrdinalIgnoreCase))
                    {
                        ownedItemKeys.Add(pendingAction.ItemKey);
                    }

                    pendingGameActionDto = new PendingGameActionDto
                    {
                        Type = pendingAction.Type,
                        OrderCode = pendingAction.OrderCode,
                        ItemKey = pendingAction.ItemKey,
                        RequestedAt = pendingAction.RequestedAt,
                        OwnedItemKeys = ownedItemKeys
                    };
                }
            }

            return Ok(ApiResponse<HeartbeatResponse>.Ok(
                new HeartbeatResponse { PendingGameAction = pendingGameActionDto },
                "Heartbeat updated."));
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
    /// Legacy/Direct Email Verification endpoint.
    /// </summary>
    [HttpPost("verify-email")]
    [EnableRateLimiting("otp-limiter")]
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
            var validationErrors = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .ToList();
            return BadRequest(ApiResponse<object>.Fail("Validation failed.", validationErrors));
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
    public IActionResult CreateSsoCode()
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            return Unauthorized(ApiResponse<object>.Fail("User identity is missing."));
        }

        var code = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        var cacheKey = SsoCacheKeyPrefix + code;
        _memoryCache.Set(
            cacheKey,
            currentUserId,
            new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(SsoCodeTtlSeconds)
            });

        var response = new SsoCodeResponse
        {
            Code = code,
            ExpiresInSeconds = SsoCodeTtlSeconds
        };

        return Ok(ApiResponse<SsoCodeResponse>.Ok(response, "SSO code generated."));
    }

    /// <summary>
    /// Exchanges a single-use SSO handoff code for a Web platform JWT and user profile.
    /// </summary>
    [HttpPost("sso-exchange")]
    [EnableRateLimiting("auth-limiter")]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ExchangeSsoCode([FromBody] SsoExchangeRequest request)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(request.Code))
        {
            return BadRequest(ApiResponse<object>.Fail("SSO code is required."));
        }

        var cacheKey = SsoCacheKeyPrefix + request.Code.Trim();
        string? userId;

        lock (SsoCodeLock)
        {
            if (!_memoryCache.TryGetValue(cacheKey, out userId) || string.IsNullOrWhiteSpace(userId))
            {
                return Unauthorized(ApiResponse<object>.Fail("Invalid or expired SSO code."));
            }

            _memoryCache.Remove(cacheKey);
        }

        try
        {
            var (user, token) = await _authService.IssueWebSessionAsync(userId);

            var userResponse = new UserResponse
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

            var response = new AuthResponse
            {
                Id = user.Id ?? string.Empty,
                Username = user.Username,
                DisplayName = user.DisplayName ?? user.Username,
                Email = user.Email,
                Role = user.Role,
                Status = user.Status,
                Token = token,
                User = userResponse,
                CreatedAt = user.CreatedAt
            };

            return Ok(ApiResponse<AuthResponse>.Ok(response, "SSO login successful."));
        }
        catch (UserBannedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                message = ex.Message,
                banInfo = ex.BanInfo
            });
        }
        catch (AccountNotVerifiedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                requiresVerification = true,
                email = ex.Email,
                username = ex.Username,
                message = ex.Message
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
}
