using System.Security.Cryptography;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Services;
using TradingPlatform.Data.Services.Email;

namespace TradingPlatform.Tests;

public sealed class UserRegistrationEmailTests
{
    [Fact]
    public async Task ResendRegistrationConfirmation_RotatesTokenAndKeepsOriginalExpiry()
    {
        var registrationId = Guid.NewGuid();
        var expiresAt = DateTimeOffset.UtcNow.AddHours(12);
        var pendingRegistration = new PendingUserRegistration(
            registrationId,
            Guid.NewGuid(),
            "new-user",
            "new-user@example.com",
            "First",
            "Last",
            "PLN",
            "password-hash",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            expiresAt);
        var store = new Mock<IUserRegistrationVerificationStore>();
        store.Setup(service => service.GetAsync(registrationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pendingRegistration);
        store.Setup(service => service.TryAcquireResendCooldownAsync(
                registrationId,
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        string? sentToken = null;
        var emailService = new Mock<IUserRegistrationEmailService>();
        emailService.Setup(service => service.SendConfirmationAsync(
                pendingRegistration.Email,
                pendingRegistration.FirstName,
                It.IsAny<string>(),
                expiresAt,
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, DateTimeOffset, CancellationToken>((_, _, token, _, _) =>
                sentToken = token)
            .Returns(Task.CompletedTask);
        string? updatedTokenHash = null;
        store.Setup(service => service.UpdateVerificationTokenHashAsync(
                registrationId,
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, string, CancellationToken>((_, hash, _) => updatedTokenHash = hash)
            .ReturnsAsync(true);
        var authService = CreateAuthService(store.Object, emailService.Object);

        var response = await authService.ResendRegistrationConfirmationAsync(registrationId);

        Assert.Equal(registrationId, response.RegistrationId);
        Assert.Equal(expiresAt, response.ExpiresAtUtc);
        Assert.NotNull(sentToken);
        Assert.Equal(registrationId.ToString("N"), sentToken.Split('.', 2)[0]);
        var secret = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(sentToken.Split('.', 2)[1]);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(secret)).ToLowerInvariant(),
            updatedTokenHash);
    }

    [Fact]
    public async Task ResendRegistrationConfirmation_DoesNotSendWhenCooldownIsActive()
    {
        var registrationId = Guid.NewGuid();
        var pendingRegistration = new PendingUserRegistration(
            registrationId,
            Guid.NewGuid(),
            "new-user",
            "new-user@example.com",
            "First",
            "Last",
            "PLN",
            "password-hash",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddHours(12));
        var store = new Mock<IUserRegistrationVerificationStore>();
        store.Setup(service => service.GetAsync(registrationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pendingRegistration);
        store.Setup(service => service.TryAcquireResendCooldownAsync(
                registrationId,
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var emailService = new Mock<IUserRegistrationEmailService>();
        var authService = CreateAuthService(store.Object, emailService.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            authService.ResendRegistrationConfirmationAsync(registrationId));

        emailService.Verify(service => service.SendConfirmationAsync(
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<DateTimeOffset>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ConfirmRegistrationEmail_RejectsMalformedTokenWithoutConsumingAStoredToken()
    {
        var store = new Mock<IUserRegistrationVerificationStore>();
        var authService = CreateAuthService(store.Object, Mock.Of<IUserRegistrationEmailService>());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            authService.ConfirmRegistrationEmailAsync("not-a-verification-token"));

        store.Verify(service => service.ConsumeVerificationTokenAsync(
            It.IsAny<Guid>(),
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Registration_RequiresEmailConfirmationBefore2FAAndCreatesConfirmedUser()
    {
        const string password = "Strong-password-123!";
        const string username = "new-user";
        const string email = "new-user@example.com";
        const string totpSecret = "totp-secret";
        var userRepository = new Mock<IUserRepository>();
        userRepository
            .Setup(repository => repository.GetByUserNameAsync(username, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        userRepository
            .Setup(repository => repository.GetByEmailAsync(email, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        var redis = new Mock<IRedisSessionService>();
        redis.Setup(service => service.IncrementCounterAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        redis.Setup(service => service.CreateSessionAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        redis.Setup(service => service.CreateSessionAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        redis.Setup(service => service.IsSessionLockedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        redis.Setup(service => service.GetFailedAttemptsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        redis.Setup(service => service.DeleteSessionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        PendingUserRegistration? pendingRegistration = null;
        string? storedVerificationHash = null;
        var registrationStore = new Mock<IUserRegistrationVerificationStore>();
        registrationStore.Setup(store => store.CreateAsync(
                It.IsAny<PendingUserRegistration>(),
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .Callback<PendingUserRegistration, string, TimeSpan, CancellationToken>((pending, hash, _, _) =>
            {
                pendingRegistration = pending;
                storedVerificationHash = hash;
            })
            .Returns(Task.CompletedTask);

        string? verificationToken = null;
        var registrationEmail = new Mock<IUserRegistrationEmailService>();
        registrationEmail.Setup(service => service.SendConfirmationAsync(
                email,
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, DateTimeOffset, CancellationToken>((_, _, token, _, _) =>
                verificationToken = token)
            .Returns(Task.CompletedTask);

        var twoFactor = new Mock<ITwoFactorService>();
        twoFactor.Setup(service => service.GenerateSecret())
            .Returns(new TwoFactorSecretDto { Secret = totpSecret, QrCodeDataUrl = "data:image/png;base64,qr" });
        twoFactor.Setup(service => service.GenerateBackupCodes())
            .Returns(["backup-code"]);
        twoFactor.Setup(service => service.VerifyCode(totpSecret, "123456"))
            .Returns(true);
        twoFactor.Setup(service => service.HashBackupCode("backup-code"))
            .Returns("backup-code-hash");

        string? mainSessionRegistrationJson = null;
        string? sessionPasswordHash = null;
        List<string>? sessionBackupCodes = null;
        var jwt = new Mock<IJwtTokenGenerator>();
        jwt.Setup(generator => generator.GenerateToken(
                It.IsAny<User>(),
                true,
                It.IsAny<TokenContext?>()))
            .Returns("temporary-registration-token");
        jwt.Setup(generator => generator.GenerateToken(
                It.IsAny<User>(),
                false,
                It.IsAny<TokenContext?>()))
            .Returns("final-user-token");

        redis.Setup(service => service.CreateSessionAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<List<string>?>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, int, string?, List<string>?, CancellationToken>(
                (sessionId, _, registrationJson, _, passwordHash, backupCodes, _) =>
                {
                    if (sessionId.StartsWith("2fa_session:", StringComparison.Ordinal))
                        return;

                    mainSessionRegistrationJson = registrationJson;
                    sessionPasswordHash = passwordHash;
                    sessionBackupCodes = backupCodes;
                })
            .ReturnsAsync(true);

        User? createdUser = null;
        userRepository.Setup(repository => repository.AddAsync(
                It.IsAny<User>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback<User, string, CancellationToken>((user, _, _) => createdUser = user)
            .Returns(Task.CompletedTask);
        userRepository.Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        userRepository.Setup(repository => repository.UpdateLastLoginAsync(
                It.IsAny<Guid>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var accountService = new Mock<IAccountService>();
        accountService.Setup(service => service.CreateMainAccountAsync(
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<decimal>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Account(
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                "account-number",
                "Main account",
                AccountType.Main,
                AccountPillar.General,
                AccountStatus.Active,
                "PLN",
                10000,
                0,
                DateTimeOffset.UtcNow));
        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(service => service.Encrypt(totpSecret)).Returns("encrypted-secret");
        var audit = new Mock<IAuditService>();
        var auditEvents = new List<RegistrationAuditEvent>();
        audit.Setup(service => service.LogRegistrationAsync(
                It.IsAny<RegistrationAuditEvent>(),
                It.IsAny<CancellationToken>()))
            .Callback<RegistrationAuditEvent, CancellationToken>((auditEvent, _) => auditEvents.Add(auditEvent))
            .Returns(Task.CompletedTask);
        var validator = new Mock<IValidator<RegisterRequest>>();
        validator.Setup(service => service.ValidateAsync(
                It.IsAny<RegisterRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());

        var service = new UserAuthService(
            userRepository.Object,
            accountService.Object,
            twoFactor.Object,
            encryption.Object,
            jwt.Object,
            redis.Object,
            registrationStore.Object,
            registrationEmail.Object,
            validator.Object,
            Mock.Of<AutoMapper.IMapper>(),
            NullLogger<UserAuthService>.Instance,
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            audit.Object);

        var emailSent = await service.RegisterInitialAsync(
            username,
            email,
            "First",
            "Last",
            password,
            "PLN");

        Assert.NotNull(pendingRegistration);
        Assert.NotNull(verificationToken);
        Assert.NotEqual(password, pendingRegistration.PasswordHash);
        Assert.NotNull(storedVerificationHash);
        twoFactor.Verify(service => service.GenerateSecret(), Times.Never);
        jwt.Verify(generator => generator.GenerateToken(
            It.IsAny<User>(),
            It.IsAny<bool>(),
            It.IsAny<TokenContext?>()), Times.Never);
        redis.Verify(redisService => redisService.CreateSessionAsync(
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<int>(),
            It.IsAny<string?>(),
            It.IsAny<List<string>?>(),
            It.IsAny<CancellationToken>()), Times.Never);

        var tokenParts = verificationToken.Split('.', 2);
        Assert.Equal(emailSent.RegistrationId.ToString("N"), tokenParts[0]);
        var secret = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(tokenParts[1]);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(secret)).ToLowerInvariant(),
            storedVerificationHash);
        registrationStore.Setup(store => store.ConsumeVerificationTokenAsync(
                emailSent.RegistrationId,
                storedVerificationHash,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(pendingRegistration);

        var twoFactorSetup = await service.ConfirmRegistrationEmailAsync(verificationToken);

        Assert.Equal("temporary-registration-token", twoFactorSetup.Token);
        Assert.Equal("data:image/png;base64,qr", twoFactorSetup.QrCodeDataUrl);
        Assert.Null(auditEvents.Single(auditEvent =>
            auditEvent.Action == RegistrationAuditAction.EmailVerificationCompleted).UserId);
        Assert.Equal(pendingRegistration.PasswordHash, sessionPasswordHash);
        Assert.Equal(["backup-code"], sessionBackupCodes);
        using (var sessionDocument = JsonDocument.Parse(mainSessionRegistrationJson!))
        {
            Assert.True(sessionDocument.RootElement.GetProperty("EmailConfirmed").GetBoolean());
        }

        var sessionId = twoFactorSetup.SessionId;
        var mainSession = new TwoFASessionData(
            pendingRegistration.UserId.ToString(),
            mainSessionRegistrationJson!,
            DateTime.UtcNow,
            DateTime.UtcNow.AddMinutes(10),
            sessionPasswordHash,
            sessionBackupCodes);
        var totpSession = new TwoFASessionData(
            pendingRegistration.UserId.ToString(),
            totpSecret,
            DateTime.UtcNow,
            DateTime.UtcNow.AddMinutes(10));
        redis.SetupSequence(redisService => redisService.GetSessionAsync(
                sessionId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(mainSession)
            .ReturnsAsync(mainSession);
        redis.SetupSequence(redisService => redisService.GetSessionAsync(
                $"2fa_session:{sessionId}",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(totpSession)
            .ReturnsAsync(totpSession);

        var completed = await service.RegisterCompleteInternalAsync(
            pendingRegistration.UserId,
            username,
            email,
            "First",
            "Last",
            "PLN",
            "123456",
            sessionId);

        Assert.Equal("final-user-token", completed.Token);
        Assert.NotNull(createdUser);
        Assert.True(createdUser.EmailConfirmed);
        Assert.True(createdUser.TwoFactorEnabled);
        Assert.Equal(pendingRegistration.UserId, auditEvents.Single(auditEvent =>
            auditEvent.Action == RegistrationAuditAction.RegistrationCompleted).UserId);
        Assert.Equal(pendingRegistration.PasswordHash, sessionPasswordHash);
        userRepository.Verify(repository => repository.AddAsync(
            It.Is<User>(user => user.EmailConfirmed && user.TwoFactorEnabled),
            pendingRegistration.PasswordHash,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegistrationEmailService_UsesConfiguredFrontendAndEscapesHtml()
    {
        EmailMessage? sentEmail = null;
        var sender = new Mock<IEmailSender>();
        sender.Setup(service => service.SendAsync(
                It.IsAny<EmailMessage>(),
                It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((message, _) => sentEmail = message)
            .Returns(Task.CompletedTask);
        var service = new UserRegistrationEmailService(
            sender.Object,
            Options.Create(new FrontendUrlOptions { BaseUrl = "https://app.example.com" }));

        await service.SendConfirmationAsync(
            "user@example.com",
            "<User>",
            "secret-token",
            DateTimeOffset.Parse("2026-12-29T12:00:00Z"));

        Assert.NotNull(sentEmail);
        Assert.Contains("https://app.example.com/register/verify-email#token=secret-token", sentEmail.TextBody);
        Assert.Contains(
            "href=\"https://app.example.com/register/verify-email#token=secret-token\"",
            sentEmail.HtmlBody);
        Assert.Contains("&lt;User&gt;", sentEmail.HtmlBody);
    }

    private static UserAuthService CreateAuthService(
        IUserRegistrationVerificationStore store,
        IUserRegistrationEmailService emailService)
    {
        var audit = new Mock<IAuditService>();
        audit.Setup(service => service.LogRegistrationAsync(
                It.IsAny<RegistrationAuditEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return new UserAuthService(
            Mock.Of<IUserRepository>(),
            Mock.Of<IAccountService>(),
            Mock.Of<ITwoFactorService>(),
            Mock.Of<IEncryptionService>(),
            Mock.Of<IJwtTokenGenerator>(),
            Mock.Of<IRedisSessionService>(),
            store,
            emailService,
            Mock.Of<IValidator<RegisterRequest>>(),
            Mock.Of<AutoMapper.IMapper>(),
            NullLogger<UserAuthService>.Instance,
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() },
            audit.Object);
    }
}
