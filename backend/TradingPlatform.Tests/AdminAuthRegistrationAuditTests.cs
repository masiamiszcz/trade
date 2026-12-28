using Microsoft.Extensions.Logging;
using Moq;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Entities;
using TradingPlatform.Data.Services;

namespace TradingPlatform.Tests;

public sealed class AdminAuthRegistrationAuditTests
{
    [Fact]
    public async Task RegisterAdminViaInviteAsync_StoresPendingDataWithoutCreatingEmptyTotpSession()
    {
        var invitation = new AdminInvitationEntity
        {
            Id = Guid.NewGuid(),
            Email = "new-admin@example.com",
            FirstName = "New",
            LastName = "Admin",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(48),
            Status = AdminInvitationStatus.Pending
        };
        var invitations = new Mock<IAdminInvitationService>();
        invitations
            .Setup(x => x.ValidateInvitationAsync("invite-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(invitation);

        var authRepository = new Mock<IAdminAuthRepository>();
        authRepository
            .Setup(x => x.GetAdminByUserNameAsync("new-admin", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        var redis = new Mock<IRedisSessionService>();
        redis
            .Setup(x => x.CreateSessionAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var audit = new Mock<IAuditService>();
        audit
            .Setup(x => x.LogRegistrationAsync(It.IsAny<RegistrationAuditEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var jwt = new Mock<IJwtTokenGenerator>();
        jwt
            .Setup(x => x.GenerateToken(It.IsAny<User>(), true, It.IsAny<TokenContext>()))
            .Returns("temporary-registration-token");

        var service = new AdminAuthService(
            invitations.Object,
            Mock.Of<IAdminInvitationEmailService>(),
            Mock.Of<ITwoFactorService>(),
            Mock.Of<IEncryptionService>(),
            jwt.Object,
            authRepository.Object,
            audit.Object,
            redis.Object,
            Mock.Of<ILogger<AdminAuthService>>());

        var response = await service.RegisterAdminViaInviteAsync(
            "invite-token",
            "new-admin",
            "StrongPassword1!");

        Assert.True(response.RequiresTwoFactorSetup);
        Assert.Equal("temporary-registration-token", response.Token);
        redis.Verify(x => x.CreateSessionAsync(
            It.Is<string>(sessionId => sessionId.StartsWith("admin_reg_data:", StringComparison.Ordinal)),
            It.IsAny<string>(),
            It.Is<string>(storedData => !string.IsNullOrWhiteSpace(storedData)),
            It.IsAny<int>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SetupTwoFactorGenerateAsync_LogsStartedEventWithoutPendingUserId()
    {
        var (service, audit, redis, twoFactor) = CreateService();
        var adminId = Guid.NewGuid();
        var processId = Guid.NewGuid();
        var sessionId = processId.ToString();
        var registrationData = System.Text.Json.JsonSerializer.Serialize(new { ProcessId = processId });
        RegistrationAuditEvent? loggedEvent = null;

        redis
            .Setup(x => x.GetSessionAsync($"admin_reg_data:{sessionId}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TwoFASessionData(
                adminId.ToString(),
                registrationData,
                DateTime.UtcNow,
                DateTime.UtcNow.AddMinutes(10)));
        redis
            .Setup(x => x.CreateSessionAsync(
                sessionId,
                adminId.ToString(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        twoFactor
            .Setup(x => x.GenerateSecret())
            .Returns(new TwoFactorSecretDto { Secret = "secret", QrCodeDataUrl = "data:image/png;base64,test" });
        audit
            .Setup(x => x.LogRegistrationAsync(It.IsAny<RegistrationAuditEvent>(), It.IsAny<CancellationToken>()))
            .Callback<RegistrationAuditEvent, CancellationToken>((auditEvent, _) => loggedEvent = auditEvent)
            .Returns(Task.CompletedTask);

        await service.SetupTwoFactorGenerateAsync(adminId, sessionId);

        Assert.NotNull(loggedEvent);
        Assert.Equal(RegistrationAuditAction.TwoFactorSetupStarted, loggedEvent!.Action);
        Assert.Equal(processId, loggedEvent.ProcessId);
        Assert.Null(loggedEvent.UserId);
    }

    [Fact]
    public async Task SetupTwoFactorGenerateAsync_LogsFailureWithoutPendingUserId()
    {
        var (service, audit, redis, _) = CreateService();
        var adminId = Guid.NewGuid();
        var sessionId = Guid.NewGuid().ToString();
        RegistrationAuditEvent? loggedEvent = null;

        redis
            .Setup(x => x.GetSessionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TwoFASessionData?)null);
        audit
            .Setup(x => x.LogRegistrationAsync(It.IsAny<RegistrationAuditEvent>(), It.IsAny<CancellationToken>()))
            .Callback<RegistrationAuditEvent, CancellationToken>((auditEvent, _) => loggedEvent = auditEvent)
            .Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.SetupTwoFactorGenerateAsync(adminId, sessionId));

        Assert.NotNull(loggedEvent);
        Assert.Equal(AuditOutcome.Failed, loggedEvent!.Outcome);
        Assert.Null(loggedEvent.UserId);
    }

    [Fact]
    public async Task SetupTwoFactorEnableAsync_LogsInvalidCodeWithoutPendingUserId()
    {
        var (service, audit, redis, twoFactor) = CreateService();
        var adminId = Guid.NewGuid();
        var processId = Guid.NewGuid();
        var sessionId = processId.ToString();
        RegistrationAuditEvent? loggedEvent = null;

        redis
            .Setup(x => x.GetSessionAsync(sessionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TwoFASessionData(
                adminId.ToString(),
                "secret",
                DateTime.UtcNow,
                DateTime.UtcNow.AddMinutes(10)));
        twoFactor
            .Setup(x => x.VerifyCode("secret", "123456"))
            .Returns(false);
        audit
            .Setup(x => x.LogRegistrationAsync(It.IsAny<RegistrationAuditEvent>(), It.IsAny<CancellationToken>()))
            .Callback<RegistrationAuditEvent, CancellationToken>((auditEvent, _) => loggedEvent = auditEvent)
            .Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SetupTwoFactorEnableAsync(
            adminId,
            "123456",
            sessionId,
            sessionId));

        Assert.NotNull(loggedEvent);
        Assert.Equal(AuditOutcome.Failed, loggedEvent!.Outcome);
        Assert.Null(loggedEvent.UserId);
    }

    private static (
        AdminAuthService Service,
        Mock<IAuditService> Audit,
        Mock<IRedisSessionService> Redis,
        Mock<ITwoFactorService> TwoFactor) CreateService()
    {
        var audit = new Mock<IAuditService>();
        var redis = new Mock<IRedisSessionService>();
        var twoFactor = new Mock<ITwoFactorService>();
        var service = new AdminAuthService(
            Mock.Of<IAdminInvitationService>(),
            Mock.Of<IAdminInvitationEmailService>(),
            twoFactor.Object,
            Mock.Of<IEncryptionService>(),
            Mock.Of<IJwtTokenGenerator>(),
            Mock.Of<IAdminAuthRepository>(),
            audit.Object,
            redis.Object,
            Mock.Of<ILogger<AdminAuthService>>());

        return (service, audit, redis, twoFactor);
    }
}
