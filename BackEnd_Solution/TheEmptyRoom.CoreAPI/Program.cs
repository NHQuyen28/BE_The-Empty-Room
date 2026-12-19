using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.OpenApi.Models;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.CoreAPI.Extensions;
using TheEmptyRoom.Infrastructure.Interfaces;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddMemoryCache();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("otp-limiter", opt =>
    {
        opt.PermitLimit = 5;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });
    options.AddFixedWindowLimiter("auth-limiter", opt =>
    {
        opt.PermitLimit = 15;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });
    options.AddPolicy("ai-limiter", httpContext =>
    {
        var partitionKey = httpContext.User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 15,
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        });
    });
    options.AddPolicy("ticket-limiter", httpContext =>
    {
        var partitionKey = httpContext.User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        });
    });
    options.AddPolicy("payment-limiter", httpContext =>
    {
        var partitionKey = httpContext.User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 15,
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        });
    });
    options.AddPolicy("friends-limiter", httpContext =>
    {
        var partitionKey = httpContext.User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        });
    });
});

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .ToList();
            var response = ApiResponse<object>.Fail("Validation failed.", errors, traceId: context.HttpContext.TraceIdentifier);
            return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(response);
        };
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy => policy
        .WithOrigins(
            "http://localhost:5173",
            "https://localhost:5173",
            "http://localhost:3000",
            "http://localhost:4173",
            "https://fe-the-empty-room.vercel.app",
            "https://fe-the-empty-r-git-6e5e9b-nguyenhuuquyen2810-gmailcoms-projects.vercel.app",
            "https://fe-the-empty-room-2qu2l38y6.vercel.app")
        .AllowAnyHeader()
        .AllowAnyMethod()
        .WithExposedHeaders("X-Total-Count", "X-Page", "X-Limit", "X-Total-Pages")
        .AllowCredentials());

    options.AddPolicy("PayOSCallbacks", policy => policy
        .AllowAnyOrigin()
        .AllowAnyHeader()
        .AllowAnyMethod());
});

// Configure Swagger with JWT Support
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "The Empty Room API",
        Version = "v1",
        Description = "API documentation for The Empty Room project"
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter JWT Bearer token only (do not prefix with 'Bearer ')"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// Register Infrastructure and Authentication Services
builder.Services.AddInfrastructureServices(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exceptionFeature = context.Features.Get<IExceptionHandlerPathFeature>();
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("GlobalExceptionHandler");
        logger.LogError(
            exceptionFeature?.Error,
            "Unhandled exception while processing {Method} {Path}. TraceId={TraceId}",
            context.Request.Method,
            exceptionFeature?.Path ?? context.Request.Path.Value,
            context.TraceIdentifier);

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        var response = ApiResponse<object>.Fail(
            "An unexpected internal server error occurred.",
            errorCode: AuthErrorCodes.InternalServerError,
            traceId: context.TraceIdentifier);
        await context.Response.WriteAsJsonAsync(response);
    });
});

// Swagger is enabled ONLY in Development or when explicitly opted in via Swagger:Enabled=true.
var swaggerEnabled = app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Swagger:Enabled");
if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "The Empty Room API v1");
        options.RoutePrefix = "swagger";
    });
}

var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
};
forwardedHeadersOptions.KnownNetworks.Clear();
forwardedHeadersOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeadersOptions);

app.UseResponseCompression();
app.UseRateLimiter();

app.UseCors("AllowFrontend");
app.UseDefaultFiles();
app.UseStaticFiles();
if (!app.Environment.IsDevelopment())
    app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Liveness probe (fast 200 OK for Render / UptimeRobot)
app.MapGet("/healthz", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow })).AllowAnonymous();

// Readiness probe (pings MongoDB with strict 2-second timeout)
app.MapGet("/healthz/ready", async (IDatabaseHealthChecker healthChecker, CancellationToken requestAborted) =>
{
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
    cts.CancelAfter(TimeSpan.FromSeconds(2));
    try
    {
        var ok = await healthChecker.PingAsync(cts.Token);
        if (ok)
        {
            return Results.Ok(new { status = "ready", database = "connected", timestamp = DateTime.UtcNow });
        }
    }
    catch
    {
        // Fall through to 503 Service Unavailable
    }

    return Results.Json(
        new { status = "unhealthy", database = "disconnected", timestamp = DateTime.UtcNow },
        statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

if (swaggerEnabled)
{
    app.MapGet("/", () => Results.Redirect("/swagger")).AllowAnonymous();
}
else
{
    app.MapGet("/", () => Results.Ok(new { service = "The Empty Room API", status = "running" })).AllowAnonymous();
}

app.Lifetime.ApplicationStarted.Register(() =>
{
    _ = BackfillDefaultSkinForUsersAsync(app.Services);
});

var payOSSettings = builder.Configuration.GetSection("PayOS").Get<TheEmptyRoom.Infrastructure.Data.PayOSSettings>();
if (payOSSettings?.IsConfigured == true && !string.IsNullOrWhiteSpace(payOSSettings.WebhookUrl))
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        _ = RegisterPayOSWebhookAsync(app.Services, payOSSettings.WebhookUrl);
    });
}

app.Run();

static async Task BackfillDefaultSkinForUsersAsync(IServiceProvider services)
{
    try
    {
        using var scope = services.CreateScope();
        var userRepo = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var updatedCount = await userRepo.EnsureDefaultSkinForAllUsersAsync();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DefaultSkinBackfill");
        logger.LogInformation("Default skin '{DefaultSkin}' backfill completed. Updated {Count} users.",
            TheEmptyRoom.Infrastructure.Models.DefaultSkins.DefaultCharacterId, updatedCount);
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DefaultSkinBackfill");
        logger.LogWarning(ex, "Default skin backfill failed during startup.");
    }
}

static async Task RegisterPayOSWebhookAsync(IServiceProvider services, string webhookUrl)
{
    try
    {
        using var scope = services.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<PayOS.PayOSClient>();
        await client.Webhooks.ConfirmAsync(webhookUrl);
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("PayOS");
        logger.LogWarning(ex, "PayOS webhook registration failed for {WebhookUrl}.", webhookUrl);
    }
}

public partial class Program { }
