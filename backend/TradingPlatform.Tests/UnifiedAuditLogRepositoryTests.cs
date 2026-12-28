using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;
using TradingPlatform.Data.Repositories;

namespace TradingPlatform.Tests;

public sealed class UnifiedAuditLogRepositoryTests
{
    [Fact]
    public void SqlServer_TranslatesSourceSortBeforeUnifiedProjection()
    {
        var options = new DbContextOptionsBuilder<TradingPlatformDbContext>()
            .UseSqlServer("Server=localhost;Database=AuditQueryTranslation;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var context = new TradingPlatformDbContext(options);

        var sql = context.RegistrationLogs
            .AsNoTracking()
            .OrderByDescending(log => log.CreatedAt)
            .ThenByDescending(log => log.Id)
            .Take(25)
            .Select(log => new UnifiedAuditLog(
                log.Id,
                "Registration",
                log.Action,
                log.UserId,
                null,
                "Unknown",
                log.Outcome,
                null,
                null,
                log.ProcessId,
                null,
                log.ErrorCode,
                log.CreatedAt,
                log.IpAddress,
                log.UserAgent,
                log.Details))
            .ToQueryString();

        Assert.Contains("ORDER BY", sql);
        Assert.Contains("[CreatedAt]", sql);
        Assert.Contains("TOP(", sql);
    }

    [Fact]
    public async Task GetPagedAsync_CombinesSourcesBeforeGlobalPagingAndFiltering()
    {
        var options = new DbContextOptionsBuilder<TradingPlatformDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new TradingPlatformDbContext(options);
        var actorId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var registrationId = Guid.NewGuid();
        var adminActionId = Guid.NewGuid();
        var userActionId = Guid.NewGuid();

        context.Users.Add(new UserEntity
        {
            Id = actorId,
            UserName = "audit-actor",
            Email = "audit@example.test",
            Role = UserRole.User
        });
        context.RegistrationLogs.Add(new RegistrationLogEntity
        {
            Id = registrationId,
            UserId = actorId,
            ProcessId = Guid.NewGuid(),
            Action = "LoginSucceeded",
            Outcome = AuditOutcome.Succeeded,
            CreatedAt = now.AddMinutes(-2)
        });
        context.AdminAuditLogs.Add(new AdminAuditLogEntity
        {
            Id = adminActionId,
            AdminId = actorId,
            Action = "UserBlocked",
            Outcome = AuditOutcome.Failed,
            CreatedAt = now.AddMinutes(-1)
        });
        context.AuditLogs.Add(new AuditLogEntity
        {
            Id = userActionId,
            UserId = actorId,
            Action = "CryptoPurchase",
            Outcome = AuditOutcome.Succeeded,
            ProcessId = Guid.NewGuid(),
            Details = "{}",
            CreatedAtUtc = now
        });
        await context.SaveChangesAsync();

        var repository = new SqlUnifiedAuditLogRepository(context);
        var firstPage = await repository.GetPagedAsync(new UnifiedAuditLogQuery(1, 2));
        var filtered = await repository.GetPagedAsync(new UnifiedAuditLogQuery(
            1,
            10,
            Search: "audit-actor",
            Category: "Administration",
            Outcome: AuditOutcome.Failed));

        Assert.Equal(3, firstPage.TotalCount);
        Assert.Equal(2, firstPage.Items.Count);
        Assert.Equal(userActionId, firstPage.Items[0].Id);
        Assert.Equal("audit-actor", firstPage.Items[0].ActorName);
        Assert.Equal("User", firstPage.Items[0].ActorRole);
        Assert.Equal(adminActionId, firstPage.Items[1].Id);
        Assert.Equal(1, filtered.TotalCount);
        var filteredLog = Assert.Single(filtered.Items);
        Assert.Equal(adminActionId, filteredLog.Id);
        Assert.Equal("audit-actor", filteredLog.ActorName);
        Assert.Equal("Admin", filteredLog.ActorRole);
    }

    [Fact]
    public async Task GetPagedAsync_PaginatesGloballyAndAppliesInclusiveDateRangeInBothSortOrders()
    {
        var options = new DbContextOptionsBuilder<TradingPlatformDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new TradingPlatformDbContext(options);
        var actorId = Guid.NewGuid();
        var start = DateTimeOffset.UtcNow;
        var actions = new[]
        {
            ("Registration", "RegistrationOld", start),
            ("Administration", "AdminMiddle", start.AddMinutes(1)),
            ("User", "UserMiddle", start.AddMinutes(2)),
            ("Registration", "RegistrationNew", start.AddMinutes(3))
        };

        context.Users.Add(new UserEntity
        {
            Id = actorId,
            UserName = "paging-actor",
            Email = "paging@example.test",
            Role = UserRole.User
        });
        context.RegistrationLogs.AddRange(
            new RegistrationLogEntity
            {
                Id = Guid.NewGuid(),
                UserId = actorId,
                ProcessId = Guid.NewGuid(),
                Action = actions[0].Item2,
                Outcome = AuditOutcome.Succeeded,
                CreatedAt = actions[0].Item3
            },
            new RegistrationLogEntity
            {
                Id = Guid.NewGuid(),
                UserId = actorId,
                ProcessId = Guid.NewGuid(),
                Action = actions[3].Item2,
                Outcome = AuditOutcome.Succeeded,
                CreatedAt = actions[3].Item3
            });
        context.AdminAuditLogs.Add(new AdminAuditLogEntity
        {
            Id = Guid.NewGuid(),
            AdminId = actorId,
            Action = actions[1].Item2,
            Outcome = AuditOutcome.Succeeded,
            CreatedAt = actions[1].Item3
        });
        context.AuditLogs.Add(new AuditLogEntity
        {
            Id = Guid.NewGuid(),
            UserId = actorId,
            Action = actions[2].Item2,
            Outcome = AuditOutcome.Succeeded,
            Details = "{}",
            CreatedAtUtc = actions[2].Item3
        });
        await context.SaveChangesAsync();

        var repository = new SqlUnifiedAuditLogRepository(context);
        var firstPage = await repository.GetPagedAsync(new UnifiedAuditLogQuery(1, 2));
        var secondPage = await repository.GetPagedAsync(new UnifiedAuditLogQuery(2, 2));
        var inclusiveRange = await repository.GetPagedAsync(new UnifiedAuditLogQuery(
            1,
            10,
            FromUtc: start.AddMinutes(1),
            ToUtc: start.AddMinutes(2),
            SortDescending: false));

        Assert.Equal(4, firstPage.TotalCount);
        Assert.Equal(new[] { "RegistrationNew", "UserMiddle" }, firstPage.Items.Select(log => log.Action));
        Assert.Equal(new[] { "AdminMiddle", "RegistrationOld" }, secondPage.Items.Select(log => log.Action));
        Assert.Equal(
            new[] { "AdminMiddle", "UserMiddle" },
            inclusiveRange.Items.Select(log => log.Action));
        Assert.Equal(2, inclusiveRange.TotalCount);
    }

    [Fact]
    public async Task GetPagedAsync_SearchesAdministrationTargetFieldsAndUserEntityType()
    {
        var options = new DbContextOptionsBuilder<TradingPlatformDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new TradingPlatformDbContext(options);
        var actorId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        var requestId = Guid.NewGuid();

        context.Users.Add(new UserEntity
        {
            Id = actorId,
            UserName = "search-actor",
            Email = "search@example.test",
            Role = UserRole.Admin
        });
        context.AdminAuditLogs.Add(new AdminAuditLogEntity
        {
            Id = Guid.NewGuid(),
            AdminId = actorId,
            Action = "InstrumentUpdated",
            Outcome = AuditOutcome.Succeeded,
            TargetType = "CfdPosition",
            TargetId = targetId,
            RequestId = requestId,
            Details = "{}",
            CreatedAt = DateTimeOffset.UtcNow
        });
        context.AuditLogs.Add(new AuditLogEntity
        {
            Id = Guid.NewGuid(),
            UserId = actorId,
            Action = "CryptoPurchase",
            Outcome = AuditOutcome.Succeeded,
            EntityType = "CryptoTransaction",
            Details = "{}",
            CreatedAtUtc = DateTimeOffset.UtcNow
        });
        await context.SaveChangesAsync();

        var repository = new SqlUnifiedAuditLogRepository(context);
        var targetTypeMatches = await repository.GetPagedAsync(new UnifiedAuditLogQuery(
            1, 10, Search: "CfdPosition"));
        var targetIdMatches = await repository.GetPagedAsync(new UnifiedAuditLogQuery(
            1, 10, Search: targetId.ToString()));
        var entityTypeMatches = await repository.GetPagedAsync(new UnifiedAuditLogQuery(
            1, 10, Search: "CryptoTransaction"));

        Assert.Equal("Administration", Assert.Single(targetTypeMatches.Items).Category);
        Assert.Equal(targetId, Assert.Single(targetIdMatches.Items).TargetId);
        Assert.Equal("User", Assert.Single(entityTypeMatches.Items).Category);
    }
}
