using System.Text;
using System.IdentityModel.Tokens.Jwt;
using AutoMapper;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;
using TradingPlatform.Api.Middleware;
using TradingPlatform.Api.Hubs;
using TradingPlatform.Core.Extensions;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Mapping;
using TradingPlatform.Core.Models;
using TradingPlatform.Core.Services;
using TradingPlatform.Data.Extensions;
using TradingPlatform.Data.Mapping;
using TradingPlatform.Api.Extensions;
using TradingPlatform.Core.Enums;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("CurrencyMappings.json", optional: false, reloadOnChange: true);

builder.Services.AddOpenApi();

builder.Services.Configure<JwtSettings>(builder.Configuration.GetSection("Jwt"));

builder.Services.AddValidators();
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddAutoMapper(
    configuration => configuration.LicenseKey = builder.Configuration["AutoMapper:LicenseKey"],
    typeof(MappingProfile).Assembly,
    typeof(DataMappingProfile).Assembly);

builder.Services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

builder.Services.AddControllers(options =>
{
    var defaultPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
    options.Filters.Add(new AuthorizeFilter(defaultPolicy));
});

builder.Services.AddCors(options =>
{
    var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
    if (allowedOrigins is null || allowedOrigins.Length == 0)
    {
        throw new InvalidOperationException("At least one CORS origin must be configured.");
    }

    options.AddPolicy("Frontend", policy =>
    {
        policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    var jwtOptions = builder.Configuration.GetSection("Jwt").Get<JwtSettings>()
        ?? throw new InvalidOperationException("JWT settings are not configured properly.");

    options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();  // Allow HTTP in development, enforce HTTPS in production
    options.SaveToken = true;
    options.MapInboundClaims = false;  // Do NOT map - preserve custom claims (sub, is_super_admin) used in controllers
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtOptions.Issuer,
        ValidAudience = jwtOptions.Audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
        ClockSkew = TimeSpan.FromMinutes(1)
    };

    // SECURITY: Validate user exists in database
    // This is the critical security fix - JWT alone is not enough
    // Every token must be backed by an active user in the database
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            var tokenId = context.Principal?.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
            if (!Guid.TryParse(tokenId, out _))
            {
                context.Fail("Invalid token ID");
                return;
            }

            // 1. Extract userId from 'sub' claim
            var userIdClaim = context.Principal?.FindFirst("sub")?.Value;
            if (string.IsNullOrEmpty(userIdClaim))
            {
                context.Fail("Invalid token - no user id");
                return;
            }

            // 2. Try parse GUID safely
            if (!Guid.TryParse(userIdClaim, out var userId))
            {
                context.Fail("Invalid token - malformed user id");
                return;
            }

            // 3. Determine if user is admin or regular user
            var roleClaim = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
            bool isAdmin = roleClaim == "Admin";

            try
            {
                var redisSessionService = context.HttpContext.RequestServices
                    .GetRequiredService<IRedisSessionService>();
                if (await redisSessionService.IsTokenRevokedAsync(tokenId!, context.HttpContext.RequestAborted))
                {
                    context.Fail("Token revoked");
                    return;
                }

                User? user = null;

                if (isAdmin)
                {
                    // Fetch admin user (using scoped service)
                    var adminAuthRepository = context.HttpContext.RequestServices
                        .GetRequiredService<IAdminAuthRepository>();
                    user = await adminAuthRepository.GetAdminByIdAsync(userId);
                }
                else
                {
                    // Fetch regular user (using scoped service)
                    var userRepository = context.HttpContext.RequestServices
                        .GetRequiredService<IUserRepository>();
                    user = await userRepository.GetByIdAsync(userId);
                }

                // 4. Validate user exists in database
                if (user == null)
                {
                    context.Fail($"User {userId} does not exist in database");
                    return;
                }

                // 5. Validate user is active
                if (user.Status != UserStatus.Active)
                {
                    context.Fail($"User {userId} is not active (status: {user.Status})");
                    return;
                }
            }
            catch (Exception ex)
            {
                var logger = context.HttpContext.RequestServices
                    .GetRequiredService<ILogger<Program>>();
                logger.LogError(ex, "Token validation error for user {UserId}: {ErrorMessage}", userIdClaim, ex.Message);
                
                context.Fail("Token validation failed");
            }
        }
    };
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("SuperAdmin", policy =>
        policy.RequireClaim("is_super_admin"));
});

builder.Services.AddDataServices(builder.Configuration);
builder.Services.AddApiServices(builder.Configuration);

// Enable HttpContext access for 2FA wrapper (extracts userId from JWT claims)
builder.Services.AddHttpContextAccessor();

// Redis for 2FA session management
// Stores TOTP secrets temporarily (not in JWT)
// Manages rate limiting (failed attempts, lockout)
var redisConnection = builder.Configuration.GetConnectionString("Redis")
    ?? throw new InvalidOperationException(
        "Redis connection string is not configured. Add 'ConnectionStrings:Redis' to appsettings.json");
var tokenRevocationRedisConnection = builder.Configuration.GetConnectionString("TokenRevocationRedis")
    ?? throw new InvalidOperationException(
        "Token revocation Redis connection string is not configured.");

builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    try
    {
        var connection = ConnectionMultiplexer.Connect(redisConnection);
        return connection;
    }
    catch (Exception ex)
    {
        throw new InvalidOperationException(
            "Failed to connect to Redis. Check configuration and service health.", ex);
    }
});

builder.Services.AddKeyedSingleton<IConnectionMultiplexer>("token-revocation", (sp, _) =>
{
    try
    {
        return ConnectionMultiplexer.Connect(tokenRevocationRedisConnection);
    }
    catch (Exception ex)
    {
        throw new InvalidOperationException(
            "Failed to connect to token revocation Redis. Check configuration and service health.", ex);
    }
});

// Register Redis session service for 2FA
builder.Services.AddScoped<IRedisSessionService>(sp => new RedisSessionService(
    sp.GetRequiredService<IConnectionMultiplexer>(),
    sp.GetRequiredKeyedService<IConnectionMultiplexer>("token-revocation"),
    sp.GetRequiredService<ILogger<RedisSessionService>>()));
builder.Services.AddScoped<IUserRegistrationVerificationStore>(sp =>
    new RedisUserRegistrationVerificationStore(sp.GetRequiredService<IConnectionMultiplexer>()));

builder.Services.AddHealthChecks()
    .AddDbContextCheck<TradingPlatform.Data.Context.TradingPlatformDbContext>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseCors("Frontend");

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

app.MapHub<CryptoPricesHub>("/hubs/prices").RequireCors("Frontend");

app.MapControllers();

// Map health checks
app.MapHealthChecks("/health");

await app.Services.ApplyDatabaseMigrationsAsync();

app.Run();

public partial class Program { }
