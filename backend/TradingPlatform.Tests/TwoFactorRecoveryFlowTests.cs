using AutoMapper;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Exceptions;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Core.Services;
using TradingPlatform.Data.Services;

namespace TradingPlatform.Tests;

public sealed class TwoFactorRecoveryFlowTests
{
    [Fact]
    public async Task UserLogin_ConsumesBackupCodeBeforeIssuingFinalToken()
    {
        var userId = Guid.NewGuid();
        var user = CreateUser(userId, UserRole.User, "[\"stored-hash\"]");
        var repository = new Mock<IUserRepository>();
        repository.Setup(x => x.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        repository.Setup(x => x.TryUpdateTwoFactorAsync(
                userId,
                user.TwoFactorSecret,
                user.BackupCodes,
                user.TwoFactorSecret,
                "[]",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        repository.Setup(x => x.UpdateLastLoginAsync(userId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var twoFactor = new Mock<ITwoFactorService>();
        twoFactor.Setup(x => x.VerifyCode("session-secret", "ABCD2345")).Returns(false);
        twoFactor.Setup(x => x.VerifyBackupCode("ABCD2345", It.IsAny<string[]>()))
            .Returns((true, 0));

        var redis = new Mock<IRedisSessionService>();
        redis.Setup(x => x.GetSessionAsync("login-session", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TwoFASessionData(
                userId.ToString(),
                "session-secret",
                DateTime.UtcNow,
                DateTime.UtcNow.AddMinutes(5)));
        redis.Setup(x => x.IsSessionLockedAsync("login-session", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        redis.Setup(x => x.GetFailedAttemptsAsync("login-session", It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        redis.Setup(x => x.DeleteSessionAsync("login-session", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var audit = new Mock<IAuditService>();
        audit.Setup(x => x.LogRegistrationAsync(It.IsAny<RegistrationAuditEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var jwt = new Mock<IJwtTokenGenerator>();
        jwt.Setup(x => x.GenerateToken(user, false, It.IsAny<TokenContext?>()))
            .Returns("final-token");

        var service = CreateUserAuthService(repository.Object, twoFactor.Object, redis.Object, audit.Object, jwt.Object);

        var result = await service.VerifyUserTwoFactorInternalAsync(userId, "ABCD2345", "login-session");

        Assert.Equal("final-token", result.Token);
        repository.Verify(x => x.TryUpdateTwoFactorAsync(
            userId,
            user.TwoFactorSecret,
            user.BackupCodes,
            user.TwoFactorSecret,
            "[]",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UserLogin_DeniesBackupCodeWhenAtomicConsumptionLosesRace()
    {
        var userId = Guid.NewGuid();
        var user = CreateUser(userId, UserRole.User, "[\"stored-hash\"]");
        var repository = new Mock<IUserRepository>();
        repository.Setup(x => x.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        repository.Setup(x => x.TryUpdateTwoFactorAsync(
                userId,
                user.TwoFactorSecret,
                user.BackupCodes,
                user.TwoFactorSecret,
                "[]",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var twoFactor = new Mock<ITwoFactorService>();
        twoFactor.Setup(x => x.VerifyCode("session-secret", "ABCD2345")).Returns(false);
        twoFactor.Setup(x => x.VerifyBackupCode("ABCD2345", It.IsAny<string[]>()))
            .Returns((true, 0));

        var redis = new Mock<IRedisSessionService>();
        redis.Setup(x => x.GetSessionAsync("login-session", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TwoFASessionData(
                userId.ToString(),
                "session-secret",
                DateTime.UtcNow,
                DateTime.UtcNow.AddMinutes(5)));
        redis.Setup(x => x.IsSessionLockedAsync("login-session", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        redis.Setup(x => x.GetFailedAttemptsAsync("login-session", It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        redis.Setup(x => x.IncrementFailedAttemptsAsync("login-session", It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var audit = new Mock<IAuditService>();
        audit.Setup(x => x.LogRegistrationAsync(It.IsAny<RegistrationAuditEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var service = CreateUserAuthService(repository.Object, twoFactor.Object, redis.Object, audit.Object);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.VerifyUserTwoFactorInternalAsync(userId, "ABCD2345", "login-session"));
    }

    [Fact]
    public async Task AdminBackupCodeRegeneration_ReplacesCodesAtomically()
    {
        var adminId = Guid.NewGuid();
        var admin = CreateUser(adminId, UserRole.Admin, "[\"stored-hash\"]");
        var repository = new Mock<IAdminAuthRepository>();
        repository.Setup(x => x.GetAdminByIdAsync(adminId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(admin);
        repository.Setup(x => x.TryUpdateAdminTwoFactorAsync(
                adminId,
                admin.TwoFactorSecret,
                admin.BackupCodes,
                admin.TwoFactorSecret,
                "[\"new-hash\"]",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var twoFactor = new Mock<ITwoFactorService>();
        twoFactor.Setup(x => x.VerifyCode("decrypted-secret", "ABCD2345")).Returns(false);
        twoFactor.Setup(x => x.VerifyBackupCode("ABCD2345", It.IsAny<string[]>()))
            .Returns((true, 0));
        twoFactor.Setup(x => x.GenerateBackupCodes()).Returns(["NEWCODE1"]);
        twoFactor.Setup(x => x.HashBackupCode("NEWCODE1")).Returns("new-hash");

        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(x => x.Decrypt(admin.TwoFactorSecret)).Returns("decrypted-secret");

        var redis = new Mock<IRedisSessionService>();
        redis.Setup(x => x.IsSessionLockedAsync($"admin-2fa-manage:{adminId:N}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        redis.Setup(x => x.DeleteSessionAsync($"admin-2fa-manage:{adminId:N}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var audit = new Mock<IAuditService>();
        audit.Setup(x => x.LogAdminActionAsync(It.IsAny<AdminAuditEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var service = new AdminAuthService(
            Mock.Of<IAdminInvitationService>(),
            Mock.Of<IAdminInvitationEmailService>(),
            twoFactor.Object,
            encryption.Object,
            Mock.Of<IJwtTokenGenerator>(),
            repository.Object,
            audit.Object,
            redis.Object,
            NullLogger<AdminAuthService>.Instance);

        var codes = await service.RegenerateBackupCodesAsync(adminId, "ABCD2345");

        Assert.Equal(["NEWCODE1"], codes);
        repository.Verify(x => x.TryUpdateAdminTwoFactorAsync(
            adminId,
            admin.TwoFactorSecret,
            admin.BackupCodes,
            admin.TwoFactorSecret,
            "[\"new-hash\"]",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UserAuthenticatorReplacement_OnlyUpdatesAfterNewTotpIsVerified()
    {
        var userId = Guid.NewGuid();
        var user = CreateUser(userId, UserRole.User, "[\"stored-hash\"]");
        const string pendingData =
            "{\"NewSecret\":\"new-secret\",\"ExpectedEncryptedSecret\":\"encrypted-secret\",\"ExpectedBackupCodes\":\"[\\\"stored-hash\\\"]\"}";
        var repository = new Mock<IUserRepository>();
        repository.Setup(x => x.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        repository.Setup(x => x.TryUpdateTwoFactorAsync(
                userId,
                "encrypted-secret",
                user.BackupCodes,
                "encrypted-new-secret",
                "[\"hash-one\"]",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var twoFactor = new Mock<ITwoFactorService>();
        twoFactor.Setup(x => x.VerifyCode("current-secret", "current-code")).Returns(true);
        twoFactor.Setup(x => x.VerifyCode("new-secret", "invalid-code")).Returns(false);
        twoFactor.Setup(x => x.VerifyCode("new-secret", "new-code")).Returns(true);
        twoFactor.Setup(x => x.GenerateSecret()).Returns(new TwoFactorSecretDto
        {
            Secret = "new-secret",
            QrCodeDataUrl = "data:image/png;base64,test"
        });
        twoFactor.Setup(x => x.GenerateBackupCodes()).Returns(["ONECODE1"]);
        twoFactor.Setup(x => x.HashBackupCode("ONECODE1")).Returns("hash-one");

        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(x => x.Decrypt("encrypted-secret")).Returns("current-secret");
        encryption.Setup(x => x.Encrypt("new-secret")).Returns("encrypted-new-secret");

        var redis = new Mock<IRedisSessionService>();
        redis.Setup(x => x.IsSessionLockedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        redis.Setup(x => x.CreateSessionAsync(
                It.IsAny<string>(),
                userId.ToString(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        redis.Setup(x => x.GetSessionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string sessionId, CancellationToken _) => new TwoFASessionData(
                userId.ToString(),
                pendingData,
                DateTime.UtcNow,
                DateTime.UtcNow.AddMinutes(10)));
        redis.Setup(x => x.DeleteSessionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        redis.Setup(x => x.IncrementFailedAttemptsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var audit = new Mock<IAuditService>();
        audit.Setup(x => x.LogRegistrationAsync(It.IsAny<RegistrationAuditEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var service = CreateUserAuthService(
            repository.Object, twoFactor.Object, redis.Object, audit.Object, encryption: encryption.Object);

        var setup = await service.Setup2FAGenerateAsync(userId, "current-code");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.Setup2FAEnableAsync(userId, setup.SessionId, "invalid-code"));
        repository.Verify(x => x.TryUpdateTwoFactorAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        var result = await service.Setup2FAEnableAsync(userId, setup.SessionId, "new-code");

        Assert.Equal(["ONECODE1"], result.BackupCodes);
        repository.Verify(x => x.TryUpdateTwoFactorAsync(
            userId,
            "encrypted-secret",
            user.BackupCodes,
            "encrypted-new-secret",
            "[\"hash-one\"]",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AdminAuthenticatorReplacement_OnlyUpdatesAfterNewTotpIsVerified()
    {
        var adminId = Guid.NewGuid();
        var admin = CreateUser(adminId, UserRole.Admin, "[\"stored-hash\"]");
        const string pendingData =
            "{\"NewSecret\":\"new-secret\",\"ExpectedEncryptedSecret\":\"encrypted-secret\",\"ExpectedBackupCodes\":\"[\\\"stored-hash\\\"]\"}";
        var repository = new Mock<IAdminAuthRepository>();
        repository.Setup(x => x.GetAdminByIdAsync(adminId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(admin);
        repository.Setup(x => x.TryUpdateAdminTwoFactorAsync(
                adminId,
                "encrypted-secret",
                admin.BackupCodes,
                "encrypted-new-secret",
                "[\"hash-one\"]",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var twoFactor = new Mock<ITwoFactorService>();
        twoFactor.Setup(x => x.VerifyCode("current-secret", "current-code")).Returns(true);
        twoFactor.Setup(x => x.VerifyCode("new-secret", "invalid-code")).Returns(false);
        twoFactor.Setup(x => x.VerifyCode("new-secret", "new-code")).Returns(true);
        twoFactor.Setup(x => x.GenerateSecret()).Returns(new TwoFactorSecretDto
        {
            Secret = "new-secret",
            QrCodeDataUrl = "data:image/png;base64,test"
        });
        twoFactor.Setup(x => x.GenerateBackupCodes()).Returns(["ONECODE1"]);
        twoFactor.Setup(x => x.HashBackupCode("ONECODE1")).Returns("hash-one");

        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(x => x.Decrypt("encrypted-secret")).Returns("current-secret");
        encryption.Setup(x => x.Encrypt("new-secret")).Returns("encrypted-new-secret");

        var redis = new Mock<IRedisSessionService>();
        redis.Setup(x => x.IsSessionLockedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        redis.Setup(x => x.CreateSessionAsync(
                It.IsAny<string>(),
                adminId.ToString(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        redis.Setup(x => x.GetSessionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string sessionId, CancellationToken _) => new TwoFASessionData(
                adminId.ToString(),
                pendingData,
                DateTime.UtcNow,
                DateTime.UtcNow.AddMinutes(10)));
        redis.Setup(x => x.DeleteSessionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        redis.Setup(x => x.IncrementFailedAttemptsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var audit = new Mock<IAuditService>();
        audit.Setup(x => x.LogAdminActionAsync(It.IsAny<AdminAuditEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var service = new AdminAuthService(
            Mock.Of<IAdminInvitationService>(),
            Mock.Of<IAdminInvitationEmailService>(),
            twoFactor.Object,
            encryption.Object,
            Mock.Of<IJwtTokenGenerator>(),
            repository.Object,
            audit.Object,
            redis.Object,
            NullLogger<AdminAuthService>.Instance);

        var setup = await service.BeginAuthenticatorReplacementAsync(adminId, "current-code");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.ConfirmAuthenticatorReplacementAsync(adminId, setup.SessionId, "invalid-code"));
        repository.Verify(x => x.TryUpdateAdminTwoFactorAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        var result = await service.ConfirmAuthenticatorReplacementAsync(adminId, setup.SessionId, "new-code");

        Assert.Equal(["ONECODE1"], result.BackupCodes);
        repository.Verify(x => x.TryUpdateAdminTwoFactorAsync(
            adminId,
            "encrypted-secret",
            admin.BackupCodes,
            "encrypted-new-secret",
            "[\"hash-one\"]",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task LoginInitial_ReportsTemporaryBlockAfterValidCredentials()
    {
        var userId = Guid.NewGuid();
        var blockedUntil = DateTimeOffset.UtcNow.AddHours(2);
        var user = CreateUser(userId, UserRole.User, "[]", UserStatus.Blocked, blockedUntil);
        var passwordHash = new PasswordHasher<User>().HashPassword(user, "ValidPassword1!");
        var repository = new Mock<IUserRepository>();
        repository.Setup(x => x.GetByUserNameOrEmailWithPasswordHashAsync(
                user.UserName, It.IsAny<CancellationToken>()))
            .ReturnsAsync((user, passwordHash));

        var redis = new Mock<IRedisSessionService>();
        redis.Setup(x => x.IncrementCounterAsync(
                It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var audit = new Mock<IAuditService>();
        audit.Setup(x => x.LogRegistrationAsync(It.IsAny<RegistrationAuditEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var service = CreateUserAuthService(
            repository.Object,
            Mock.Of<ITwoFactorService>(),
            redis.Object,
            audit.Object);

        var exception = await Assert.ThrowsAsync<UserAccountBlockedException>(
            () => service.LoginInitialAsync(user.UserName, "ValidPassword1!"));

        Assert.False(exception.IsPermanent);
        Assert.Equal(blockedUntil, exception.BlockedUntilUtc);
        redis.Verify(x => x.CreateSessionAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    private static UserAuthService CreateUserAuthService(
        IUserRepository repository,
        ITwoFactorService twoFactor,
        IRedisSessionService redis,
        IAuditService audit,
        IJwtTokenGenerator? jwt = null,
        IEncryptionService? encryption = null)
        => new(
            repository,
            Mock.Of<IAccountService>(),
            twoFactor,
            encryption ?? Mock.Of<IEncryptionService>(),
            jwt ?? Mock.Of<IJwtTokenGenerator>(),
            redis,
            Mock.Of<IUserRegistrationVerificationStore>(),
            Mock.Of<IUserRegistrationEmailService>(),
            Mock.Of<IValidator<RegisterRequest>>(),
            Mock.Of<IMapper>(),
            NullLogger<UserAuthService>.Instance,
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            audit);

    private static User CreateUser(
        Guid userId,
        UserRole role,
        string backupCodes,
        UserStatus status = UserStatus.Active,
        DateTimeOffset? blockedUntilUtc = null)
        => new(
            userId,
            "test-user",
            "test@example.test",
            "Test",
            "User",
            role,
            true,
            true,
            "encrypted-secret",
            backupCodes,
            status,
            BlockedUntilUtc: blockedUntilUtc);
}
