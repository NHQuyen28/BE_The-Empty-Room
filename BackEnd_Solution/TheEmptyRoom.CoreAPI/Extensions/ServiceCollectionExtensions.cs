using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Repositories;
using TheEmptyRoom.Infrastructure.Services;
using TheEmptyRoom.Infrastructure.Ultilities;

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

        // JWT Configuration
        services.Configure<JwtSettings>(
            configuration.GetSection(JwtSettings.SectionName));
        services.AddSingleton<JwtTokenGenerator>();

        // Repositories & Services
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IPaidItemRepository, PaidItemRepository>();
        services.AddScoped<IUserPaidItemRepository, UserPaidItemRepository>();
        services.AddScoped<IPayOSPaymentService, PayOSPaymentService>();
        services.AddTransient<EmailSender>();
        services.AddScoped<IGameSaveService, GameSaveService>();

        // JWT Authentication
        var jwtSettings = configuration.GetSection(JwtSettings.SectionName).Get<JwtSettings>();
        var secretKey = jwtSettings?.SecretKey ?? "DefaultFallbackSecretKey_PleaseConfigureInAppSettings";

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
                ValidIssuer = jwtSettings?.Issuer,
                ValidAudience = jwtSettings?.Audience,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey)),
                ClockSkew = TimeSpan.Zero
            };
        });

        services.AddAuthorization();

        return services;
    }
}
