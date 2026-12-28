using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MsSql;
using Testcontainers.Redis;
using TradingPlatform.Core.Enums;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.IntegrationTests;

public sealed class IntegrationTestFixture : IAsyncLifetime
{
    private const string JwtSigningKey = "IntegrationTestOnly-Key-Must-Be-At-Least-32-Bytes";
    private readonly MsSqlContainer _sqlContainer = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
        .WithPassword("Aa1!IntegrationTestOnlyPassword")
        .Build();
    private readonly RedisContainer _redisContainer = new RedisBuilder("redis:7-alpine").Build();

    private IntegrationApiFactory? _factory;
    private HttpClient? _client;

    public HttpClient Client => _client
        ?? throw new InvalidOperationException("The integration API client has not been started.");
    public IServiceProvider Services => _factory?.Services
        ?? throw new InvalidOperationException("The integration API host has not been started.");

    public async Task InitializeAsync()
    {
        await _sqlContainer.StartAsync();
        await _redisContainer.StartAsync();

        var sqlConnectionString = new SqlConnectionStringBuilder(_sqlContainer.GetConnectionString())
        {
            InitialCatalog = "TradingPlatformIntegrationTests",
            TrustServerCertificate = true,
            Encrypt = false,
            Pooling = false,
        }.ConnectionString;

        var redisConnectionString = _redisContainer.GetConnectionString();
        var overrides = new Dictionary<string, string>
        {
            ["ConnectionStrings__DefaultConnection"] = sqlConnectionString,
            ["ConnectionStrings__Redis"] = redisConnectionString,
            ["ConnectionStrings__TokenRevocationRedis"] = redisConnectionString,
            ["Jwt__Issuer"] = "TradingPlatform.IntegrationTests",
            ["Jwt__Audience"] = "TradingPlatform.IntegrationTests",
            ["Jwt__Key"] = JwtSigningKey,
            ["Cors__AllowedOrigins__0"] = "https://localhost",
            ["BinanceCsv__Enabled"] = "false",
        };
        var previousValues = overrides.Keys.ToDictionary(
            key => key,
            Environment.GetEnvironmentVariable);

        try
        {
            foreach (var (key, value) in overrides)
            {
                Environment.SetEnvironmentVariable(key, value);
            }

            _factory = new IntegrationApiFactory(
                sqlConnectionString,
                redisConnectionString,
                JwtSigningKey);
            _client = _factory.CreateClient();
        }
        finally
        {
            foreach (var (key, value) in previousValues)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    public string CreateUserToken(Guid userId)
    {
        var credentials = new Microsoft.IdentityModel.Tokens.SigningCredentials(
            new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                System.Text.Encoding.UTF8.GetBytes(JwtSigningKey)),
            Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256);
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
            issuer: "TradingPlatform.IntegrationTests",
            audience: "TradingPlatform.IntegrationTests",
            claims:
            [
                new System.Security.Claims.Claim("sub", userId.ToString()),
                new System.Security.Claims.Claim(
                    System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Jti,
                    Guid.NewGuid().ToString()),
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: credentials);
        return new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(token);
    }

    public async Task SeedAccountsAsync(Guid userId, Guid mainAccountId, Guid subaccountId)
    {
        await using var scope = Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TradingPlatformDbContext>();
        var now = DateTimeOffset.UtcNow;

        dbContext.Users.Add(new UserEntity
        {
            Id = userId,
            UserName = $"test_{userId:N}"[..20],
            Email = $"{userId:N}@example.test",
            FirstName = "Test",
            LastName = "User",
            PasswordHash = "not-used-by-integration-tests",
            SecurityStamp = Guid.NewGuid().ToString("N"),
            Status = UserStatus.Active,
            Role = UserRole.User,
            EmailConfirmed = true,
            BaseCurrency = "USD",
            CreatedAtUtc = now,
        });

        dbContext.Accounts.AddRange(
            new AccountEntity
            {
                Id = mainAccountId,
                UserId = userId,
                AccountNumber = $"MAIN-{mainAccountId:N}"[..25],
                Name = "Test main account",
                AccountType = AccountType.Main,
                Pillar = AccountPillar.General,
                Status = AccountStatus.Active,
                Currency = "USD",
                AvailableBalance = 1_000m,
                ReservedBalance = 0m,
                CreatedAtUtc = now,
            },
            new AccountEntity
            {
                Id = subaccountId,
                UserId = userId,
                ParentAccountId = mainAccountId,
                AccountNumber = $"SUB-{subaccountId:N}"[..25],
                Name = "Test subaccount",
                AccountType = AccountType.Subaccount,
                Pillar = AccountPillar.General,
                Status = AccountStatus.Active,
                Currency = "USD",
                AvailableBalance = 10m,
                ReservedBalance = 0m,
                CreatedAtUtc = now,
            });

        await dbContext.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _redisContainer.DisposeAsync();
        await _sqlContainer.DisposeAsync();
    }
}
