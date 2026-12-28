using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Core.Services;

namespace TradingPlatform.Tests;

public sealed class AuditServiceTests
{
    [Fact]
    public async Task GetUnifiedAuditLogsPagedAsync_DoesNotExposeRegistrationProcessId()
    {
        var processId = Guid.NewGuid();
        var unifiedRepository = new Mock<IUnifiedAuditLogRepository>();
        unifiedRepository
            .Setup(repository => repository.GetPagedAsync(
                It.IsAny<UnifiedAuditLogQuery>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(((IReadOnlyList<UnifiedAuditLog>)new[]
            {
                new UnifiedAuditLog(
                    Guid.NewGuid(),
                    "Registration",
                    "LoginStarted",
                    null,
                    null,
                    "Unknown",
                    AuditOutcome.Started,
                    null,
                    null,
                    processId,
                    null,
                    null,
                    DateTimeOffset.UtcNow,
                    null,
                    null,
                    null)
            }, 1));
        var service = new AuditService(
            Mock.Of<IRegistrationAuditLogRepository>(),
            Mock.Of<IAdminAuditLogRepository>(),
            Mock.Of<IAuditLogRepository>(),
            unifiedRepository.Object);

        var page = await service.GetUnifiedAuditLogsPagedAsync(new UnifiedAuditLogQuery(1, 25));

        Assert.Null(Assert.Single(page.Items).ProcessId);
        Assert.Equal(1, page.TotalCount);
    }

    [Fact]
    public async Task GetUnifiedAuditLogsPagedAsync_MapsPageMetadataAndReturnsEmptyPagesConsistently()
    {
        var processId = Guid.NewGuid();
        var unifiedRepository = new Mock<IUnifiedAuditLogRepository>();
        unifiedRepository
            .Setup(repository => repository.GetPagedAsync(
                It.IsAny<UnifiedAuditLogQuery>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(((IReadOnlyList<UnifiedAuditLog>)new[]
            {
                new UnifiedAuditLog(
                    Guid.NewGuid(),
                    "User",
                    "CryptoPurchase",
                    Guid.NewGuid(),
                    "trader",
                    "User",
                    AuditOutcome.Succeeded,
                    "CryptoTransaction",
                    Guid.NewGuid(),
                    processId,
                    null,
                    null,
                    DateTimeOffset.UtcNow,
                    null,
                    null,
                    "{\"symbol\":\"BTCUSDT\"}")
            }, 5));
        var service = new AuditService(
            Mock.Of<IRegistrationAuditLogRepository>(),
            Mock.Of<IAdminAuditLogRepository>(),
            Mock.Of<IAuditLogRepository>(),
            unifiedRepository.Object);

        var page = await service.GetUnifiedAuditLogsPagedAsync(new UnifiedAuditLogQuery(2, 2));
        unifiedRepository
            .Setup(repository => repository.GetPagedAsync(
                It.IsAny<UnifiedAuditLogQuery>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(((IReadOnlyList<UnifiedAuditLog>)Array.Empty<UnifiedAuditLog>(), 0));
        var emptyPage = await service.GetUnifiedAuditLogsPagedAsync(new UnifiedAuditLogQuery(1, 25));

        Assert.Equal(2, page.Page);
        Assert.Equal(2, page.PageSize);
        Assert.Equal(5, page.TotalCount);
        Assert.Equal(3, page.TotalPages);
        var mappedLog = Assert.Single(page.Items);
        Assert.Equal("CryptoTransaction", mappedLog.TargetType);
        Assert.Equal(processId, mappedLog.ProcessId);
        Assert.Equal("{\"symbol\":\"BTCUSDT\"}", mappedLog.Details);
        Assert.Empty(emptyPage.Items);
        Assert.Equal(1, emptyPage.TotalPages);
    }

    [Fact]
    public async Task LogRegistrationAsync_AllowsUnknownUserAndHashesIdentifier()
    {
        var registrations = new Mock<IRegistrationAuditLogRepository>();
        var adminLogs = new Mock<IAdminAuditLogRepository>();
        var userLogs = new Mock<IAuditLogRepository>();
        RegistrationAuditLog? savedLog = null;
        registrations.Setup(x => x.AddAsync(It.IsAny<RegistrationAuditLog>(), It.IsAny<CancellationToken>()))
            .Callback<RegistrationAuditLog, CancellationToken>((log, _) => savedLog = log)
            .Returns(Task.CompletedTask);
        registrations.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var service = new AuditService(
            registrations.Object,
            adminLogs.Object,
            userLogs.Object,
            Mock.Of<IUnifiedAuditLogRepository>());

        await service.LogRegistrationAsync(new RegistrationAuditEvent(
            null,
            null,
            RegistrationAuditAction.LoginFailed,
            AuditOutcome.Failed,
            SubjectIdentifier: "  user@example.com "));

        Assert.NotNull(savedLog);
        Assert.NotEqual(Guid.Empty, savedLog!.Id);
        Assert.NotEqual(Guid.Empty, savedLog.ProcessId);
        Assert.Null(savedLog.UserId);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes("USER@EXAMPLE.COM"))).ToLowerInvariant(),
            savedLog.SubjectIdentifierHash);
        Assert.DoesNotContain("user@example.com", savedLog.SubjectIdentifierHash);
        registrations.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task LogUserActionAsync_RejectsEmptyUserId()
    {
        var registrations = new Mock<IRegistrationAuditLogRepository>();
        var adminLogs = new Mock<IAdminAuditLogRepository>();
        var userLogs = new Mock<IAuditLogRepository>();
        var service = new AuditService(
            registrations.Object,
            adminLogs.Object,
            userLogs.Object,
            Mock.Of<IUnifiedAuditLogRepository>());

        await Assert.ThrowsAsync<ArgumentException>(() => service.LogUserActionAsync(
            new UserAuditEvent(Guid.Empty, "CryptoPurchase", AuditOutcome.Succeeded)));

        userLogs.Verify(x => x.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task LogRegistrationAsync_PersistsFailuresThroughAnIsolatedScope()
    {
        var currentRegistrationRepository = new Mock<IRegistrationAuditLogRepository>();
        var isolatedRegistrationRepository = new Mock<IRegistrationAuditLogRepository>();
        isolatedRegistrationRepository
            .Setup(x => x.AddAsync(It.IsAny<RegistrationAuditLog>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        isolatedRegistrationRepository
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        using var provider = new ServiceCollection()
            .AddScoped<IRegistrationAuditLogRepository>(_ => isolatedRegistrationRepository.Object)
            .BuildServiceProvider();
        var service = new AuditService(
            currentRegistrationRepository.Object,
            Mock.Of<IAdminAuditLogRepository>(),
            Mock.Of<IAuditLogRepository>(),
            Mock.Of<IUnifiedAuditLogRepository>(),
            provider.GetRequiredService<IServiceScopeFactory>());

        await service.LogRegistrationAsync(new RegistrationAuditEvent(
            null,
            Guid.NewGuid(),
            RegistrationAuditAction.RegistrationFailed,
            AuditOutcome.Failed,
            ErrorCode: "REGISTRATION_REJECTED"));

        isolatedRegistrationRepository.Verify(
            x => x.AddAsync(It.IsAny<RegistrationAuditLog>(), It.IsAny<CancellationToken>()),
            Times.Once);
        isolatedRegistrationRepository.Verify(
            x => x.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
        currentRegistrationRepository.Verify(
            x => x.AddAsync(It.IsAny<RegistrationAuditLog>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
