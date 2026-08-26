using Microsoft.OpenApi.Models;
using TheEmptyRoom.CoreAPI.Extensions;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddCors(options =>
{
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

// Configure the HTTP request pipeline.
//if (app.Environment.IsDevelopment())
//{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "The Empty Room API v1");
        options.RoutePrefix = "swagger";
    });
//}

app.UseCors("PayOSCallbacks");
if (!app.Environment.IsDevelopment())
    app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

var payOSSettings = builder.Configuration.GetSection("PayOS").Get<TheEmptyRoom.Infrastructure.Data.PayOSSettings>();
if (payOSSettings?.IsConfigured == true && !string.IsNullOrWhiteSpace(payOSSettings.WebhookUrl))
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        _ = RegisterPayOSWebhookAsync(app.Services, payOSSettings.WebhookUrl);
    });
}

app.Run();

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
