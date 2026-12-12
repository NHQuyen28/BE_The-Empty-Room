using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Services;

public class OtpService : IOtpService
{
    private readonly IOtpTokenRepository _otpTokenRepository;
    private readonly AuthOptions _authOptions;

    public OtpService(
        IOtpTokenRepository otpTokenRepository,
        IOptions<AuthOptions> authOptions)
    {
        _otpTokenRepository = otpTokenRepository;
        _authOptions = authOptions.Value;
    }

    private static string GenerateSecureOtp()
    {
        return RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
    }

    public async Task<string> IssueOtpAsync(string userId, string purpose, bool enforceCooldown = false)
    {
        var now = DateTime.UtcNow;
        if (enforceCooldown)
        {
            var existing = await _otpTokenRepository.GetAsync(userId, purpose);
            if (existing != null && (now - existing.LastSentAt) < _authOptions.OtpResendCooldown)
            {
                var cooldownSeconds = (int)_authOptions.OtpResendCooldown.TotalSeconds;
                throw new InvalidOperationException($"Please wait {cooldownSeconds} seconds before requesting a new OTP.");
            }
        }

        var code = GenerateSecureOtp();
        await _otpTokenRepository.UpsertAsync(new OtpToken
        {
            UserId = userId,
            Purpose = purpose,
            Code = code,
            Attempts = 0,
            LastSentAt = now,
            ExpiresAt = now.Add(_authOptions.OtpTtl),
            CreatedAt = now
        });

        return code;
    }

    public async Task<string> IssuePasswordResetTokenAsync(string userId)
    {
        var resetToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var now = DateTime.UtcNow;
        await _otpTokenRepository.UpsertAsync(new OtpToken
        {
            UserId = userId,
            Purpose = OtpPurpose.PasswordResetToken,
            Code = resetToken,
            Attempts = 0,
            LastSentAt = now,
            ExpiresAt = now.Add(_authOptions.OtpTtl),
            CreatedAt = now
        });

        return resetToken;
    }

    public async Task<bool> HasActiveOtpAsync(string userId, string purpose)
    {
        var existingOtp = await _otpTokenRepository.GetAsync(userId, purpose);
        return existingOtp != null
            && !string.IsNullOrWhiteSpace(existingOtp.Code)
            && existingOtp.ExpiresAt > DateTime.UtcNow
            && existingOtp.Attempts < _authOptions.EffectiveMaxOtpAttempts;
    }

    public async Task<bool> ValidateBooleanAsync(string userId, string purpose, string inputCode, bool deleteOnSuccess)
    {
        var status = await _otpTokenRepository.ValidateAndConsumeAtomicAsync(
            userId,
            purpose,
            inputCode,
            DateTime.UtcNow,
            _authOptions.EffectiveMaxOtpAttempts,
            deleteOnSuccess);

        return status == OtpConsumeStatus.Success;
    }

    public async Task ValidateAndConsumeOrThrowAsync(
        string userId,
        string purpose,
        string inputCode,
        string expiredMessage,
        string invalidMessage)
    {
        var status = await _otpTokenRepository.ValidateAndConsumeAtomicAsync(
            userId,
            purpose,
            inputCode,
            DateTime.UtcNow,
            _authOptions.EffectiveMaxOtpAttempts,
            deleteOnSuccess: true);

        switch (status)
        {
            case OtpConsumeStatus.Success:
                return;
            case OtpConsumeStatus.LockedOut:
                throw new InvalidOperationException("Too many failed attempts. Please request a new OTP.");
            case OtpConsumeStatus.NotFoundOrExpired:
                throw new InvalidOperationException(expiredMessage);
            default:
                throw new InvalidOperationException(invalidMessage);
        }
    }

    public async Task ValidateAndConsumeResetCredentialOrThrowAsync(string userId, string otpOrToken)
    {
        var trimmedKey = otpOrToken.Trim();
        var now = DateTime.UtcNow;
        var maxAttempts = _authOptions.EffectiveMaxOtpAttempts;

        // 1. Try secure PasswordResetToken atomically first
        var resetTokenStatus = await _otpTokenRepository.ValidateAndConsumeAtomicAsync(
            userId,
            OtpPurpose.PasswordResetToken,
            trimmedKey,
            now,
            maxAttempts,
            deleteOnSuccess: true);

        if (resetTokenStatus == OtpConsumeStatus.Success)
        {
            await _otpTokenRepository.DeleteAsync(userId, OtpPurpose.ResetPassword);
            return;
        }

        if (resetTokenStatus == OtpConsumeStatus.LockedOut)
        {
            throw new InvalidOperationException("Too many failed attempts. Please request a new password reset.");
        }

        // 2. Fallback to ResetPassword OTP with strict atomic MaxOtpAttempts enforcement
        var otpStatus = await _otpTokenRepository.ValidateAndConsumeAtomicAsync(
            userId,
            OtpPurpose.ResetPassword,
            trimmedKey,
            now,
            maxAttempts,
            deleteOnSuccess: true);

        if (otpStatus == OtpConsumeStatus.Success)
        {
            await _otpTokenRepository.DeleteAsync(userId, OtpPurpose.PasswordResetToken);
            return;
        }

        if (otpStatus == OtpConsumeStatus.LockedOut)
        {
            throw new InvalidOperationException("Too many failed attempts. Please request a new OTP.");
        }

        throw new InvalidOperationException("Invalid or expired reset token/OTP. Please request a new password reset.");
    }

    public async Task ClearPasswordResetTokensAsync(string userId)
    {
        await _otpTokenRepository.DeleteAsync(userId, OtpPurpose.PasswordResetToken);
        await _otpTokenRepository.DeleteAsync(userId, OtpPurpose.ResetPassword);
    }
}

