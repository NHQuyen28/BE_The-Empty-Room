using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Models;
using Xunit;

namespace TheEmptyRoom.Tests;

/// <summary>
/// End-to-end tests for Option 1 AAA Session Control:
/// - Web-to-Web strict single-session block (no takeover) while cross-platform Game is allowed
/// - Game same-device crash reconnect (deviceId match bypasses 90s TTL immediately)
/// - Game different-device conflict -> 409 ALREADY_ONLINE (canTakeover=true, requiresOtp=true, maskedEmail)
/// - Email OTP session takeover (request-takeover-otp + confirm-takeover) immediately kicking old Game device
/// </summary>
public class SessionTakeoverTests
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) req.Content = JsonContent.Create(body);
        return req;
    }

    [Fact]
    public async Task WebOnline_BlocksSecondWebWithoutTakeover_ButAllowsGameSimultaneously()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("web_player", "webplayer@ter.com", "Pass123!");
        using var client = factory.CreateClient();

        // 1. Web login #1 succeeds
        var web1 = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "web",
            DeviceId = "CHROME-1"
        });
        Assert.Equal(HttpStatusCode.OK, web1.StatusCode);

        // 2. Web login #2 (even with same or different deviceId) is strictly blocked with canTakeover = false
        var web2 = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "web",
            DeviceId = "CHROME-1"
        });
        Assert.Equal(HttpStatusCode.Conflict, web2.StatusCode);
        var conflict = await web2.Content.ReadFromJsonAsync<AuthErrorResponse>(JsonOpts);
        Assert.NotNull(conflict);
        Assert.Equal("ALREADY_ONLINE", conflict!.ErrorCode);
        Assert.False(conflict.CanTakeover ?? true);
        Assert.False(conflict.RequiresOtp ?? true);
        Assert.Null(conflict.MaskedEmail);

        // 3. Game login while Web is online succeeds simultaneously
        var game1 = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "game",
            DeviceId = "UNITY-PC-A"
        });
        Assert.Equal(HttpStatusCode.OK, game1.StatusCode);

        var updated = await factory.Users.GetByIdAsync(user.Id!);
        Assert.True(updated!.IsWebOnline);
        Assert.True(updated.IsGameOnline);
        Assert.Equal("UNITY-PC-A", updated.ActiveGameDeviceId);
    }

    [Fact]
    public async Task GameOnline_SameDeviceId_AllowsImmediateCrashReconnect_AndRevokesOldJwt()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("crash_player", "crash@ter.com", "Pass123!");
        using var client = factory.CreateClient();

        // 1. Game login from PC-A
        var firstRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "game",
            DeviceId = "UNITY-PC-A"
        });
        Assert.Equal(HttpStatusCode.OK, firstRes.StatusCode);
        var firstToken = (await firstRes.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.Token;

        // 2. Same PC-A crashes & immediately logs in again without waiting 90s TTL -> 200 OK
        var reconnectRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "game",
            DeviceId = "UNITY-PC-A"
        });
        Assert.Equal(HttpStatusCode.OK, reconnectRes.StatusCode);
        var secondToken = (await reconnectRes.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.Token;
        Assert.NotEqual(firstToken, secondToken);

        // 3. Old pre-crash JWT is immediately rejected (401 SESSION_REVOKED), new JWT works
        var oldHb = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/heartbeat", firstToken));
        Assert.Equal(HttpStatusCode.Unauthorized, oldHb.StatusCode);

        var newHb = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/heartbeat", secondToken));
        Assert.Equal(HttpStatusCode.OK, newHb.StatusCode);
    }

    [Fact]
    public async Task RequestTakeoverOtp_RejectsWebPlatformAndWrongPassword()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("guard_player", "guard@ter.com", "Pass123!");
        using var client = factory.CreateClient();

        // Request takeover OTP for "web" must be rejected (400)
        var webTakeoverRes = await client.PostAsJsonAsync("/api/auth/request-takeover-otp", new RequestTakeoverOtpRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "web"
        });
        Assert.Equal(HttpStatusCode.BadRequest, webTakeoverRes.StatusCode);

        // Request takeover OTP with wrong password must fail (401)
        var badPassRes = await client.PostAsJsonAsync("/api/auth/request-takeover-otp", new RequestTakeoverOtpRequest
        {
            UsernameOrEmail = user.Username,
            Password = "WrongPassword!",
            Platform = "game"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, badPassRes.StatusCode);
    }

    [Fact]
    public async Task GameOnline_DifferentDevice_Returns409WithTakeoverMetadata_AndOtpTakeoverKicksOldDevice()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("gamer_pro", "player@ter.com", "Pass123!");
        using var client = factory.CreateClient();

        // 1. Device A logs into Game
        var loginA = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "game",
            DeviceId = "PC-A"
        });
        Assert.Equal(HttpStatusCode.OK, loginA.StatusCode);
        var tokenA = (await loginA.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts))!.Data!.Token;

        // 2. Device B tries to log into Game -> 409 ALREADY_ONLINE with canTakeover=true, requiresOtp=true, maskedEmail
        var loginB = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "game",
            DeviceId = "PC-B"
        });
        Assert.Equal(HttpStatusCode.Conflict, loginB.StatusCode);
        var conflict = await loginB.Content.ReadFromJsonAsync<AuthErrorResponse>(JsonOpts);
        Assert.NotNull(conflict);
        Assert.Equal("ALREADY_ONLINE", conflict!.ErrorCode);
        Assert.True(conflict.CanTakeover);
        Assert.True(conflict.RequiresOtp);
        Assert.Equal("p***@ter.com", conflict.MaskedEmail);

        // 3. Request takeover OTP for "game" succeeds and stores OTP with purpose = session_takeover
        var reqOtpRes = await client.PostAsJsonAsync("/api/auth/request-takeover-otp", new RequestTakeoverOtpRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "game"
        });
        Assert.Equal(HttpStatusCode.OK, reqOtpRes.StatusCode);
        var otpToken = await factory.OtpTokens.GetAsync(user.Id!, OtpPurpose.SessionTakeover);
        Assert.NotNull(otpToken);
        Assert.Equal(6, otpToken!.Code.Length);

        // 4. Confirm takeover with wrong OTP fails (400) and keeps Device A alive
        var wrongOtpRes = await client.PostAsJsonAsync("/api/auth/confirm-takeover", new ConfirmTakeoverRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            OTPCode = "000000",
            Platform = "game",
            DeviceId = "PC-B"
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongOtpRes.StatusCode);
        var stillAliveA = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/heartbeat", tokenA));
        Assert.Equal(HttpStatusCode.OK, stillAliveA.StatusCode);

        // 5. Confirm takeover with valid OTP succeeds, returns JWT for PC-B, and kicks PC-A immediately
        var confirmRes = await client.PostAsJsonAsync("/api/auth/confirm-takeover", new ConfirmTakeoverRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            OTPCode = otpToken.Code,
            Platform = "game",
            DeviceId = "PC-B"
        });
        Assert.Equal(HttpStatusCode.OK, confirmRes.StatusCode);
        var confirmBody = await confirmRes.Content.ReadFromJsonAsync<ApiResponse<AuthResponse>>(JsonOpts);
        Assert.True(confirmBody!.Success);
        var tokenB = confirmBody.Data!.Token;
        Assert.False(string.IsNullOrWhiteSpace(tokenB));

        // 6. Device A is kicked on next heartbeat AND on any [Authorize] endpoint
        var kickedHb = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/heartbeat", tokenA));
        Assert.Equal(HttpStatusCode.Unauthorized, kickedHb.StatusCode);
        var kickedMe = await client.SendAsync(Authorized(HttpMethod.Get, "/api/users/me", tokenA));
        Assert.Equal(HttpStatusCode.Unauthorized, kickedMe.StatusCode);

        // 7. Device B is active and owns ActiveGameDeviceId = "PC-B"
        var activeHbB = await client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/heartbeat", tokenB));
        Assert.Equal(HttpStatusCode.OK, activeHbB.StatusCode);
        var dbUser = await factory.Users.GetByIdAsync(user.Id!);
        Assert.Equal("PC-B", dbUser!.ActiveGameDeviceId);

        // 8. Consumed OTP cannot be reused
        var replayRes = await client.PostAsJsonAsync("/api/auth/confirm-takeover", new ConfirmTakeoverRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            OTPCode = otpToken.Code,
            Platform = "game",
            DeviceId = "PC-C"
        });
        Assert.Equal(HttpStatusCode.BadRequest, replayRes.StatusCode);
    }

    [Fact]
    public async Task GameOnline_NoDeviceIdSent_StillBlocksSecondLoginWithTakeoverFlag()
    {
        using var factory = new WebPlatformTestFactory();
        var user = factory.SeedUser("legacy_unity", "legacy@ter.com", "Pass123!");
        using var client = factory.CreateClient();

        // Backward compatibility: older Unity builds that don't send deviceId
        var first = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "game"
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            UsernameOrEmail = user.Username,
            Password = "Pass123!",
            Platform = "game"
        });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var conflict = await second.Content.ReadFromJsonAsync<AuthErrorResponse>(JsonOpts);
        Assert.Equal("ALREADY_ONLINE", conflict!.ErrorCode);
        Assert.True(conflict.CanTakeover);
        Assert.True(conflict.RequiresOtp);
    }
}
