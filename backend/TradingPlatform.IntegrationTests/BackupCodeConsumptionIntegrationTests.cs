using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.IntegrationTests;

public sealed class BackupCodeConsumptionIntegrationTests(IntegrationTestFixture fixture)
    : IClassFixture<IntegrationTestFixture>
{
    [Fact]
    public async Task BackupCodeCompareAndSwap_AllowsOnlyOneConcurrentConsumption()
    {
        var userId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        const string storedCodes = "[\"stored-hash\"]";

        await using (var seedScope = fixture.Services.CreateAsyncScope())
        {
            var dbContext = seedScope.ServiceProvider.GetRequiredService<TradingPlatformDbContext>();
            dbContext.Users.AddRange(
                CreateUser(userId, UserRole.User, storedCodes),
                CreateUser(adminId, UserRole.Admin, storedCodes));
            await dbContext.SaveChangesAsync();
        }

        var userResults = await Task.WhenAll(
            UpdateUserAsync(userId, storedCodes, "[\"user-winner-a\"]"),
            UpdateUserAsync(userId, storedCodes, "[\"user-winner-b\"]"));
        var adminResults = await Task.WhenAll(
            UpdateAdminAsync(adminId, storedCodes, "[\"admin-winner-a\"]"),
            UpdateAdminAsync(adminId, storedCodes, "[\"admin-winner-b\"]"));

        Assert.Single(userResults, updated => updated);
        Assert.Single(adminResults, updated => updated);

        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var verifyContext = verifyScope.ServiceProvider.GetRequiredService<TradingPlatformDbContext>();
        var users = await verifyContext.Users
            .AsNoTracking()
            .Where(user => user.Id == userId || user.Id == adminId)
            .ToDictionaryAsync(user => user.Id);

        Assert.Contains(users[userId].BackupCodes, new[] { "[\"user-winner-a\"]", "[\"user-winner-b\"]" });
        Assert.Contains(users[adminId].BackupCodes, new[] { "[\"admin-winner-a\"]", "[\"admin-winner-b\"]" });
    }

    private async Task<bool> UpdateUserAsync(Guid userId, string oldCodes, string newCodes)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IUserRepository>()
            .TryUpdateTwoFactorAsync(userId, "encrypted-secret", oldCodes, "encrypted-secret", newCodes);
    }

    private async Task<bool> UpdateAdminAsync(Guid adminId, string oldCodes, string newCodes)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAdminAuthRepository>()
            .TryUpdateAdminTwoFactorAsync(adminId, "encrypted-secret", oldCodes, "encrypted-secret", newCodes);
    }

    private static UserEntity CreateUser(Guid id, UserRole role, string backupCodes)
        => new()
        {
            Id = id,
            UserName = $"factor_{id:N}"[..20],
            Email = $"{id:N}@example.test",
            FirstName = "Test",
            LastName = "User",
            PasswordHash = "not-used-by-integration-tests",
            SecurityStamp = Guid.NewGuid().ToString("N"),
            Status = UserStatus.Active,
            Role = role,
            BaseCurrency = "USD",
            EmailConfirmed = true,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            TwoFactorEnabled = true,
            TwoFactorSecret = "encrypted-secret",
            BackupCodes = backupCodes
        };
}
