using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.IntegrationTests;

public sealed class ExpiredUserBlockIntegrationTests(IntegrationTestFixture fixture)
    : IClassFixture<IntegrationTestFixture>
{
    [Fact]
    public async Task UnblockExpiredUsersAsync_OnlyActivatesExpiredTemporaryBlocks()
    {
        var now = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var expiredId = Guid.NewGuid();
        var boundaryId = Guid.NewGuid();
        var futureId = Guid.NewGuid();
        var permanentId = Guid.NewGuid();
        var deletedId = Guid.NewGuid();
        var activeWithPastDeadlineId = Guid.NewGuid();
        var userIds = new[]
        {
            expiredId,
            boundaryId,
            futureId,
            permanentId,
            deletedId,
            activeWithPastDeadlineId
        };

        await using (var seedScope = fixture.Services.CreateAsyncScope())
        {
            var dbContext = seedScope.ServiceProvider.GetRequiredService<TradingPlatformDbContext>();
            dbContext.Users.AddRange(
                CreateUser(expiredId, UserStatus.Blocked, now.AddTicks(-1), "expired"),
                CreateUser(boundaryId, UserStatus.Blocked, now, "boundary"),
                CreateUser(futureId, UserStatus.Blocked, now.AddTicks(1), "future"),
                CreateUser(permanentId, UserStatus.Blocked, null, "permanent"),
                CreateUser(deletedId, UserStatus.Deleted, now.AddTicks(-1), "deleted"),
                CreateUser(activeWithPastDeadlineId, UserStatus.Active, now.AddTicks(-1), "active"));
            await dbContext.SaveChangesAsync();
        }

        int unblockedCount;
        await using (var repositoryScope = fixture.Services.CreateAsyncScope())
        {
            var repository = repositoryScope.ServiceProvider.GetRequiredService<IUserRepository>();
            unblockedCount = await repository.UnblockExpiredUsersAsync(now);
        }

        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var verifyContext = verifyScope.ServiceProvider.GetRequiredService<TradingPlatformDbContext>();
        var users = await verifyContext.Users
            .AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id);

        Assert.Equal(2, unblockedCount);
        AssertUnblocked(users[expiredId]);
        AssertUnblocked(users[boundaryId]);
        Assert.Equal(UserStatus.Blocked, users[futureId].Status);
        Assert.Equal(now.AddTicks(1), users[futureId].BlockedUntilUtc);
        Assert.Equal("future", users[futureId].BlockReason);
        Assert.Equal(UserStatus.Blocked, users[permanentId].Status);
        Assert.Null(users[permanentId].BlockedUntilUtc);
        Assert.Equal("permanent", users[permanentId].BlockReason);
        Assert.Equal(UserStatus.Deleted, users[deletedId].Status);
        Assert.Equal(UserStatus.Active, users[activeWithPastDeadlineId].Status);
        Assert.Equal(now.AddTicks(-1), users[activeWithPastDeadlineId].BlockedUntilUtc);
    }

    private static UserEntity CreateUser(
        Guid id,
        UserStatus status,
        DateTimeOffset? blockedUntilUtc,
        string reason)
        => new()
        {
            Id = id,
            UserName = $"block_{id:N}"[..20],
            Email = $"{id:N}@example.test",
            FirstName = "Test",
            LastName = "User",
            PasswordHash = "not-used-by-integration-tests",
            SecurityStamp = Guid.NewGuid().ToString("N"),
            Status = status,
            Role = UserRole.User,
            EmailConfirmed = true,
            BaseCurrency = "USD",
            CreatedAtUtc = DateTimeOffset.UtcNow,
            BlockedUntilUtc = blockedUntilUtc,
            BlockReason = reason
        };

    private static void AssertUnblocked(UserEntity user)
    {
        Assert.Equal(UserStatus.Active, user.Status);
        Assert.Null(user.BlockedUntilUtc);
        Assert.Null(user.BlockReason);
    }
}
