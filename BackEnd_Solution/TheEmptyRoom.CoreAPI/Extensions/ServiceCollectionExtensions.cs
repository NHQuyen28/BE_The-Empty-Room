using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Repositories;
using TheEmptyRoom.Infrastructure.Services;
using TheEmptyRoom.Infrastructure.Utilities;

namespace TheEmptyRoom.CoreAPI.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services, 
        IConfiguration configuration)
    {
        // MongoDB Configuration
        services.Configure<MongoDbSettings>(
            configuration.GetSection(MongoDbSettings.SectionName));
        services.AddSingleton<MongoDbContext>();
        services.AddSingleton<IDatabaseHealthChecker, MongoDatabaseHealthChecker>();
        services.AddSingleton<IMongoTransactionRunner, MongoTransactionRunner>();
        services.Configure<PaymentSettings>(
            configuration.GetSection(PaymentSettings.SectionName));
        services.AddHostedService<PaymentExpiryBackgroundService>();

        services.Configure<PayOSSettings>(
            configuration.GetSection(PayOSSettings.SectionName));
        services.AddSingleton<PayOS.PayOSClient>(sp =>
        {
            var settings = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PayOSSettings>>().Value;
            return new PayOS.PayOSClient(new PayOS.PayOSOptions
            {
                ClientId = settings.ClientId,
                ApiKey = settings.ApiKey,
                ChecksumKey = settings.ChecksumKey
            });
        });

        // Gemini / Pangea AI Configuration
        services.Configure<GeminiSettings>(
            configuration.GetSection(GeminiSettings.SectionName));
        services.AddHttpClient<IPangeaAiService, PangeaAiService>();

        // Cloudinary Image Storage Configuration
        services.Configure<CloudinarySettings>(
            configuration.GetSection(CloudinarySettings.SectionName));

        // Auth & Email Configuration
        services.Configure<AuthOptions>(
            configuration.GetSection(AuthOptions.SectionName));
        services.Configure<EmailSettings>(
            configuration.GetSection(EmailSettings.SectionName));
        services.AddHttpClient(EmailSender.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        // Repositories & Services
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IOtpTokenRepository, OtpTokenRepository>();
        services.AddScoped<ISsoCodeRepository, SsoCodeRepository>();
        services.AddScoped<IAdminAuditLogRepository, AdminAuditLogRepository>();
        services.AddScoped<IPaymentReconciliationRepository, PaymentReconciliationRepository>();
        services.AddScoped<IRewardTicketRepository, RewardTicketRepository>();
        services.AddScoped<IFriendshipRepository, FriendshipRepository>();
        services.AddScoped<ITicketTransferRepository, TicketTransferRepository>();
        services.AddScoped<IFriendService, FriendService>();
        services.AddScoped<IRewardTicketService, RewardTicketService>();
        services.AddScoped<IOtpService, OtpService>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<ISsoService, SsoService>();
        services.AddScoped<IUserProfileService, UserProfileService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<ISkinRepository, SkinRepository>();
        services.AddScoped<INewsRepository, NewsRepository>();
        services.AddScoped<IAdminDashboardService, AdminDashboardService>();
        services.AddScoped<IFileStorageService, FileStorageService>();
        services.AddScoped<IPayOSPaymentService, PayOSPaymentService>();
        services.AddTransient<EmailSender>();

        // JWT Configuration & Authentication
        var jwtSettings = configuration.GetSection(JwtSettings.SectionName).Get<JwtSettings>() ?? new JwtSettings();
        var secretKey = jwtSettings.SecretKey;
        if (string.IsNullOrWhiteSpace(secretKey))
        {
            var env = configuration["ASPNETCORE_ENVIRONMENT"] ?? "Production";
            if (string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase))
            {
                secretKey = "DevelopmentOnlyFallbackSecretKey_MustConfigureRealKeyInAppSettings!";
                jwtSettings.SecretKey = secretKey;
            }
            else
            {
                throw new InvalidOperationException("JwtSettings:SecretKey is required for production security. Please configure it in your settings or environment variables.");
            }
        }
        else if (Encoding.UTF8.GetByteCount(secretKey) < 32)
        {
            throw new InvalidOperationException("JwtSettings:SecretKey must be at least 32 bytes (256 bits) long for HMAC-SHA256.");
        }

        services.Configure<JwtSettings>(options =>
        {
            options.SecretKey = secretKey;
            options.Issuer = jwtSettings.Issuer;
            options.Audience = jwtSettings.Audience;
            options.ExpiryInDays = jwtSettings.ExpiryInDays;
        });
        services.AddSingleton<JwtTokenGenerator>();

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = jwtSettings.Issuer,
                ValidAudience = jwtSettings.Audience,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey)),
                ClockSkew = TimeSpan.Zero
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                    var platform = context.Principal?.FindFirstValue("platform");
                    var sessionId = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Jti);

                    if (string.IsNullOrWhiteSpace(userId) ||
                        string.IsNullOrWhiteSpace(platform) ||
                        string.IsNullOrWhiteSpace(sessionId))
                    {
                        context.Fail("SESSION_REVOKED");
                        return;
                    }

                    var sessionService = context.HttpContext.RequestServices.GetRequiredService<ISessionService>();
                    var isActive = await sessionService.IsSessionActiveAsync(userId, platform, sessionId);
                    if (!isActive)
                    {
                        context.Fail("SESSION_REVOKED");
                    }
                }
            };
        });

        services.AddAuthorization();

        return services;
    }
}
